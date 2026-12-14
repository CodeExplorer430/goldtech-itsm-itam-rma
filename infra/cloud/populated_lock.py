"""PostgreSQL session advisory lock with libpq TCP keepalives and active liveness checks."""
from contextlib import contextmanager
import io
import selectors
import subprocess
import threading

KEEPALIVE_CONNINFO = 'keepalives=1 keepalives_idle=30 keepalives_interval=10 keepalives_count=3'


def advisory_lock_oid_pair(lock_id):
    """Split a 64-bit PostgreSQL advisory lock key into pg_locks (classid, objid)."""
    if type(lock_id) is not int or lock_id < 0 or lock_id >= (1 << 63):
        raise ValueError('Invalid PostgreSQL advisory lock identifier')
    return (lock_id >> 32) & 0xFFFFFFFF, lock_id & 0xFFFFFFFF


def _read_line_with_timeout(stream, timeout):
    try:
        stream.fileno()
    except (AttributeError, io.UnsupportedOperation, ValueError):
        return stream.readline()
    with selectors.DefaultSelector() as selector:
        selector.register(stream, selectors.EVENT_READ)
        if not selector.select(timeout=timeout):
            return None
        return stream.readline()


class AdvisoryLockGuard:
    """Fail-closed liveness guard for a PostgreSQL session advisory lock.

    Never reconnects after lock loss; callers must abort immediately if assert_held() fails.
    """

    def __init__(self, session, lock_id, *, backend_pid=None, session_app_name=None,
                 exec_sql=None, heartbeat_timeout=10, heartbeat_interval=None):
        self._session = session
        self.lock_id = lock_id
        self.backend_pid = backend_pid
        self.session_app_name = session_app_name
        self._exec_sql = exec_sql
        self._heartbeat_timeout = heartbeat_timeout
        self._classid, self._objid = advisory_lock_oid_pair(lock_id)
        self._closed = False
        self._lost = False
        self._lock = threading.Lock()
        self._stop_event = threading.Event()
        self._heartbeat_thread = None
        if heartbeat_interval is not None and heartbeat_interval > 0:
            self._heartbeat_thread = threading.Thread(
                target=self._heartbeat_loop, args=(heartbeat_interval,), daemon=True,
            )
            self._heartbeat_thread.start()

    def _heartbeat_loop(self, interval):
        while not self._stop_event.wait(interval):
            try:
                self.assert_held()
            except Exception:
                return

    def mark_closed(self):
        self._stop_event.set()
        if self._heartbeat_thread is not None and self._heartbeat_thread.is_alive():
            self._heartbeat_thread.join(timeout=5)
        with self._lock:
            self._closed = True

    def assert_held(self, *, exec_sql=None):
        """Verify lock process liveness, TCP responsiveness (SELECT 1), and pg_locks ownership."""
        with self._lock:
            return self._assert_held_locked(exec_sql=exec_sql)

    def _assert_held_locked(self, *, exec_sql=None):
        if self._closed or self._lost:
            raise ValueError('Database advisory lock is closed or lost; aborting fail-closed')
        if self._session.poll() is not None:
            self._lost = True
            raise ValueError('Database advisory lock session exited; aborting fail-closed')
        query = (
            'SELECT CASE WHEN (SELECT 1) = 1 AND EXISTS ('
            'SELECT 1 FROM pg_locks '
            "WHERE locktype = 'advisory' "
            'AND pid = pg_backend_pid() '
            'AND granted '
            'AND objsubid = 1 '
            f'AND classid = {self._classid}::oid '
            f'AND objid = {self._objid}::oid'
            ") THEN 't' ELSE 'f' END;\n"
        )
        try:
            self._session.stdin.write(query)
            self._session.stdin.flush()
            line = _read_line_with_timeout(self._session.stdout, self._heartbeat_timeout)
        except (BrokenPipeError, OSError, ValueError):
            self._lost = True
            raise ValueError('Database advisory lock connection failed; aborting fail-closed') from None
        if line is None or line.strip() != 't' or self._session.poll() is not None:
            self._lost = True
            raise ValueError('Database advisory lock lost or pg_locks ownership missing; aborting fail-closed')
        checker = exec_sql if exec_sql is not None else self._exec_sql
        if checker is not None and self.backend_pid is not None:
            if type(self.backend_pid) is not int or self.backend_pid < 1:
                self._lost = True
                raise ValueError('Invalid advisory lock backend PID')
            try:
                owner_check = checker(
                    'SELECT EXISTS ('
                    'SELECT 1 FROM pg_locks '
                    "WHERE locktype = 'advisory' "
                    f'AND pid = {self.backend_pid} '
                    'AND granted '
                    'AND objsubid = 1 '
                    f'AND classid = {self._classid}::oid '
                    f'AND objid = {self._objid}::oid'
                    ');'
                )
            except Exception:
                self._lost = True
                raise ValueError('Database advisory lock pg_locks verification failed; aborting fail-closed') from None
            if str(owner_check).strip() not in ('t', 'true'):
                self._lost = True
                raise ValueError('Database advisory lock missing from pg_locks; aborting fail-closed')
        return True


@contextmanager
def open_advisory_lock(psql_bin, env, lock_id, *, session_app_name=None, exec_sql=None,
                       acquire_timeout=30, heartbeat_timeout=10, heartbeat_interval=None,
                       unavailable_message='Database advisory lock is unavailable'):
    """Acquire a PostgreSQL session advisory lock with TCP keepalives and yield an AdvisoryLockGuard."""
    advisory_lock_oid_pair(lock_id)
    lock_env = dict(env)
    if session_app_name is not None:
        lock_env['PGAPPNAME'] = session_app_name
    with subprocess.Popen(
        [psql_bin, '-XqwAt', '-v', 'ON_ERROR_STOP=1', '-d', KEEPALIVE_CONNINFO],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
        text=True, env=lock_env,
    ) as session:
        guard = None
        try:
            session.stdin.write(
                f"SELECT (CASE WHEN pg_try_advisory_lock({lock_id}) THEN 't' ELSE 'f' END) "
                "|| '|' || pg_backend_pid()::text;\n"
            )
            session.stdin.flush()
            raw = _read_line_with_timeout(session.stdout, acquire_timeout)
            if raw is None:
                raise ValueError(unavailable_message)
            text = raw.strip()
            if '|' in text:
                locked, pid_str = text.split('|', 1)
                if locked not in ('t', 'true') or not pid_str.isdigit():
                    raise ValueError(unavailable_message)
                backend_pid = int(pid_str)
            elif text in ('t', 'true'):
                backend_pid = None
            else:
                raise ValueError(unavailable_message)
            guard = AdvisoryLockGuard(
                session, lock_id, backend_pid=backend_pid,
                session_app_name=session_app_name, exec_sql=exec_sql,
                heartbeat_timeout=heartbeat_timeout,
                heartbeat_interval=heartbeat_interval,
            )
            yield guard
        finally:
            if guard is not None:
                guard.mark_closed()
            session.terminate()
            try:
                session.wait(timeout=10)
            except subprocess.TimeoutExpired:
                session.kill()
