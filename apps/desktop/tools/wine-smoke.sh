#!/usr/bin/env bash
# EXPERIMENTAL Wine smoke for the WPF workbench. Wine is NOT a supported WPF/.NET runtime: a PASS here never means
# native Windows UI validation (that stays NATIVE_WINDOWS_UI_UNVERIFIED unless run on real Windows).
#
# Safety rules enforced below:
#  * uses ONLY a fresh prefix under apps/desktop/TestResults/wine/ (git-ignored); refuses ~/.wine or any other path
#  * no apt/sudo/winetricks, no global Wine config, no machine-wide DLL mapping (mshtml/winemenubuilder disabled via per-process
#    env only: no gecko prompt, no desktop entries outside the prefix). Do NOT disable mscoree: CoreCLR loads R2R framework
#    assemblies through the OS loader and Wine's builtin mscoree stub is required for IL-only images (run 1 failed that way).
#  * every stage is time-boxed; a silent exit is never a PASS
#  * cleanup kills only processes whose environment carries OUR prefix, and removes only OUR prefix
# Usage: tools/wine-smoke.sh [--keep-prefix] [--skip-publish]
set -uo pipefail

KEEP_PREFIX=0; SKIP_PUBLISH=0
for a in "$@"; do case "$a" in --keep-prefix) KEEP_PREFIX=1;; --skip-publish) SKIP_PUBLISH=1;; esac; done

HERE=$(cd "$(dirname "$0")" && pwd)
DESK=$(cd "$HERE/.." && pwd)
REPO=$(git -C "$DESK" rev-parse --show-toplevel)
BASE="$DESK/TestResults/wine"
PREFIX="$BASE/prefix"
PUB="$BASE/publish"
RUN_ID=$(date -u +%Y%m%dT%H%M%SZ)
OUT="$BASE/$RUN_ID"
START=$(date +%s)
DEADLINE=$((START + 900))
mkdir -p "$OUT"
cd "$OUT" || exit 66   # Wine writes crash dumps (backtrace.txt) into the working directory; keep them inside the ignored output dir

log() { printf '%s %s\n' "$(date -u +%H:%M:%S)" "$*" | tee -a "$OUT/run.log"; }
over_deadline() { [ "$(date +%s)" -gt "$DEADLINE" ]; }

# ---------- isolation guard ----------
real() { readlink -f "$1" 2>/dev/null || echo "$1"; }
if [ "$(real "$PREFIX")" = "$(real "$HOME/.wine")" ] || [[ "$(real "$PREFIX")" != "$(real "$BASE")"/* ]]; then
  log "REFUSING: prefix $PREFIX is not inside $BASE"; exit 64
fi
if ! git -C "$REPO" check-ignore -q "$OUT/x"; then log "REFUSING: $OUT is not git-ignored"; exit 64; fi
command -v wine >/dev/null || { log "wine not installed"; exit 65; }
[ -n "${DISPLAY:-}" ] || { log "no DISPLAY (graphical session required)"; exit 65; }

export WINEPREFIX="$PREFIX" WINEARCH=win64 WINEDLLOVERRIDES="mshtml,winemenubuilder.exe=" WINEDEBUG="err+all,fixme-all" WINEESYNC=1
unset WINELOADER WINEDLLPATH

prefix_pids() { # Wine/Windows processes whose environment carries OUR prefix (never this script or its subshells)
  local p c
  for p in /proc/[0-9]*; do
    p=${p#/proc/}
    [ "$p" = "$$" ] || [ "$p" = "$BASHPID" ] && continue
    c=$(cat "/proc/$p/comm" 2>/dev/null) || continue
    [[ "$c" =~ wine|\.exe|Goldtech|dotnet|explorer|services|winedevice|plugplay|svchost|rpcss|conhost|start ]] || continue
    { tr '\0' '\n' < "/proc/$p/environ" | grep -qx "WINEPREFIX=$PREFIX"; } 2>/dev/null && echo "$p"
  done
}
cleanup() {
  log "cleanup: stopping dedicated wineserver and leftover prefix processes"
  timeout 20 wineserver -k >/dev/null 2>&1
  sleep 1
  for p in $(prefix_pids); do kill -9 "$p" 2>/dev/null; done
  sleep 1
  { echo "prefix processes after cleanup: $(prefix_pids | wc -l)"; } >> "$OUT/isolation.txt"
  if [ "$KEEP_PREFIX" = 0 ] && [[ "$(real "$PREFIX")" == "$(real "$BASE")"/* ]]; then
    du -sh "$PREFIX" 2>/dev/null | sed 's/^/prefix size before removal: /' >> "$OUT/isolation.txt"
    rm -rf -- "$PREFIX"
    echo "prefix removed: $([ -e "$PREFIX" ] && echo NO || echo yes)" >> "$OUT/isolation.txt"
  else
    echo "prefix kept (--keep-prefix)" >> "$OUT/isolation.txt"
  fi
  echo "default ~/.wine exists after: $([ -e "$HOME/.wine" ] && echo YES || echo no)" >> "$OUT/isolation.txt"
  echo "home state after:  applications=$(ls -A "$HOME/.local/share/applications" 2>/dev/null | md5sum | cut -c1-12) mime=$(ls -A "$HOME/.local/share/mime" 2>/dev/null | md5sum | cut -c1-12)" >> "$OUT/isolation.txt"
  echo "wine processes (any prefix) after: $(pgrep -fc 'wineserver|wine64|wine-preloader' || true)" >> "$OUT/isolation.txt"
}
trap cleanup EXIT

# ---------- environment + isolation record ----------
{
  echo "run: $RUN_ID"; echo "wine: $(wine --version 2>&1)"; echo "kernel: $(uname -srm)"; echo "os: $(lsb_release -ds 2>/dev/null)"
  echo "arch: $(dpkg --print-architecture) foreign=$(dpkg --print-foreign-architectures | tr '\n' ' ')"
  echo "session: ${XDG_SESSION_TYPE:-?} DISPLAY=$DISPLAY"
  echo "gpu: $(glxinfo -B 2>/dev/null | grep -m1 'OpenGL renderer' | cut -d: -f2)"
  echo "dotnet sdk: $(cd "$REPO" && dotnet --version 2>&1)"
} > "$OUT/environment.txt"
{
  echo "prefix: $PREFIX"
  echo "default ~/.wine exists before: $([ -e "$HOME/.wine" ] && echo YES || echo no)"
  echo "wine processes (any prefix) before: $(pgrep -fc 'wineserver|wine64|wine-preloader' || true)"
  echo "prefix processes before: $(prefix_pids | wc -l)"
  echo "home state before: applications=$(ls -A "$HOME/.local/share/applications" 2>/dev/null | md5sum | cut -c1-12) mime=$(ls -A "$HOME/.local/share/mime" 2>/dev/null | md5sum | cut -c1-12)"
} > "$OUT/isolation.txt"
cat "$OUT/environment.txt" "$OUT/isolation.txt" | tee -a "$OUT/run.log" >/dev/null

STATUS="PASS"; REASON=""
block() { STATUS="BLOCKED_UNSUPPORTED_RUNTIME"; REASON="$1"; log "BLOCKED: $1"; }
fail()  { [ "$STATUS" = "PASS" ] && STATUS="FAIL"; REASON="${REASON:+$REASON; }$1"; log "FAIL: $1"; }
tail_err() { tail -n 40 "$1" 2>/dev/null | grep -iE "err:|exception|fail|cannot|unable|0x8007|hostfxr|coreclr|wpf|presentation" | head -8; }

# ---------- publish (win-x64 self-contained, no trimming/single-file) ----------
if [ "$SKIP_PUBLISH" = 0 ]; then
  for proj in Goldtech.Desktop Goldtech.Desktop.SmokeTests; do
    target=$([ "$proj" = Goldtech.Desktop ] && echo app || echo smoke)
    log "publish $proj -> $PUB/$target"
    if ! timeout 600 dotnet publish "$DESK/$proj/$proj.csproj" -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true -p:RestoreLockedMode=true \
         -o "$PUB/$target" > "$OUT/publish-$target.log" 2>&1; then
      log "ERROR_PUBLISH for $proj (see publish-$target.log)"; STATUS="ERROR_PUBLISH"; REASON="dotnet publish failed for $proj"; break
    fi
  done
fi
[ "$STATUS" = "ERROR_PUBLISH" ] && { echo "$STATUS" > "$OUT/verdict.txt"; echo "WINE_VERDICT=$STATUS"; exit 1; }
{ echo "app publish: $(ls "$PUB/app" | wc -l) files, $(du -sh "$PUB/app" | cut -f1)"; echo "runtime pack: $(ls "$PUB/app" | grep -m1 -i '^coreclr.dll')"
  echo "WindowsBase version: $(strings -el "$PUB/app/WindowsBase.dll" 2>/dev/null | head -0)"; } >> "$OUT/environment.txt"
APP_EXE="$PUB/app/Goldtech.Desktop.exe"; SMOKE_EXE="$PUB/smoke/Goldtech.Desktop.SmokeTests.exe"
[ -f "$APP_EXE" ] && [ -f "$SMOKE_EXE" ] || { log "published executables missing"; echo ERROR_PUBLISH > "$OUT/verdict.txt"; exit 1; }
# Security floor for the runtime bundled into the self-contained build; raise it with each .NET security release.
if ! python3 -I - "$PUB/app/Goldtech.Desktop.runtimeconfig.json" "$PUB/smoke/Goldtech.Desktop.SmokeTests.runtimeconfig.json" > "$OUT/bundled-runtime.txt" <<'PY'
import json, sys
floor, bad = (10, 0, 15), False
for path in sys.argv[1:]:
    frameworks = json.load(open(path))["runtimeOptions"].get("includedFrameworks") or []
    bad |= not frameworks
    for f in frameworks:
        old = tuple(int(p) for p in f["version"].split("-")[0].split(".")) < floor
        bad |= old
        print(path.rsplit("/", 1)[-1], f["name"], f["version"], "BELOW_FLOOR" if old else "ok")
sys.exit(1 if bad else 0)
PY
then
  log "bundled runtime is missing or below the security floor:"; tee -a "$OUT/run.log" < "$OUT/bundled-runtime.txt"
  echo ERROR_PUBLISH > "$OUT/verdict.txt"; echo "WINE_VERDICT=ERROR_PUBLISH"; exit 1
fi
# ---------- provenance / recovery manifest (answers: "can this exact binary set be rebuilt?") ----------
python3 - "$OUT" "$REPO" "$PUB" "$DESK" <<'PY'
import hashlib, json, os, subprocess, sys
out, repo, pub, desk = sys.argv[1:5]
def git(*a):
    return subprocess.run(["git", "-C", repo, *a], capture_output=True, text=True).stdout.strip()
def sha(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()
trees = {}
for name in ("app", "smoke"):
    root = os.path.join(pub, name)
    files = sorted(os.path.relpath(os.path.join(d, f), root) for d, _, fs in os.walk(root) for f in fs)
    entries = [(rel, sha(os.path.join(root, rel))) for rel in files]
    agg = hashlib.sha256("".join(f"{h}  {r}\n" for r, h in entries).encode()).hexdigest()
    with open(os.path.join(out, f"publish-{name}.sha256"), "w") as f:
        f.writelines(f"{h}  {r}\n" for r, h in entries)
    trees[name] = {"files": len(entries), "aggregateSha256": agg}
status = git("status", "--porcelain", "--", "apps/desktop")
locks = {os.path.relpath(os.path.join(d, f), desk): sha(os.path.join(d, f))
         for d, _, fs in os.walk(desk) if "/obj" not in d and "/bin" not in d and "TestResults" not in d for f in fs if f == "packages.lock.json"}
manifest = {
    "purpose": "Recovery record for the experimental Wine run. Rebuild from this commit with the command below and compare aggregateSha256.",
    "sourceCommit": git("rev-parse", "HEAD"),
    "branch": git("rev-parse", "--abbrev-ref", "HEAD"),
    "desktopTreeDirty": bool(status),
    "desktopTreeDirtyFiles": status.splitlines()[:50],
    "exactRebuildPossible": not status,
    "publishCommand": "dotnet publish apps/desktop/<project>/<project>.csproj -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true -p:RestoreLockedMode=true -o <dir>",
    "dotnetSdk": subprocess.run(["dotnet", "--version"], capture_output=True, text=True, cwd=repo).stdout.strip(),
    "lockFiles": locks,
    "publishTrees": trees,
    "note": "Publish output is not guaranteed bit-for-bit reproducible across machines (timestamps, R2R). A matching aggregate proves identity of this run; a mismatch after rebuild needs file-level review. Not Windows evidence.",
}
json.dump(manifest, open(os.path.join(out, "provenance.json"), "w"), indent=2)
PY
winpath() { winepath -w "$1" 2>/dev/null | tr -d '\r'; }

# ---------- fresh prefix ----------
log "wineboot --init (fresh dedicated prefix)"
timeout 150 wineboot --init > "$OUT/wineboot.log" 2>&1; rc=$?
timeout 30 wineserver -w >/dev/null 2>&1
if [ $rc -ne 0 ] || [ ! -f "$PREFIX/system.reg" ]; then block "wineboot failed (exit $rc): $(tail_err "$OUT/wineboot.log" | head -3 | tr '\n' ' ')"; fi

# virtual desktop inside the dedicated prefix only (keeps windows off the user's desktop and screenshot-able)
if [ "$STATUS" = "PASS" ]; then
  wine reg add 'HKCU\Software\Wine\Explorer' /v Desktop /d GoldtechSmoke /f >/dev/null 2>&1
  wine reg add 'HKCU\Software\Wine\Explorer\Desktops' /v GoldtechSmoke /d 1920x1080 /f >/dev/null 2>&1
fi

shot() { # $1 = output png; capture the Wine desktop window (or root as a fallback)
  local wid; wid=$(wmctrl -l 2>/dev/null | grep -i 'GoldtechSmoke' | head -1 | awk '{print $1}')
  if [ -n "$wid" ]; then import -window "$wid" "$1" 2>/dev/null; else import -window root "$1" 2>/dev/null; fi
  [ -s "$1" ]
}
stddev() { identify -format '%[fx:standard_deviation]' "$1" 2>/dev/null || echo 0; }

# ---------- Tier 1: the real shipped artifact ----------
T1_STATE="skipped"
if [ "$STATUS" = "PASS" ] && ! over_deadline; then
  log "Tier 1: launching $APP_EXE --demo"
  wine "$APP_EXE" --demo > "$OUT/tier1.stdout" 2> "$OUT/tier1.stderr" &
  T1_PID=$!
  alive_for=0
  for i in $(seq 1 40); do
    sleep 1
    if kill -0 "$T1_PID" 2>/dev/null; then alive_for=$i; else break; fi
    [ "$i" = 20 ] && shot "$OUT/tier1.png"
  done
  if kill -0 "$T1_PID" 2>/dev/null; then
    T1_STATE="alive_${alive_for}s"
    [ -s "$OUT/tier1.png" ] || shot "$OUT/tier1.png"
    SD=$(stddev "$OUT/tier1.png")
    log "Tier 1: process alive ${alive_for}s, screenshot stddev=$SD"
    if grep -qiE "unhandled exception|fatal error|err:.*(ntdll|wpf|presentation)" "$OUT/tier1.stderr"; then fail "Tier 1: error text in stderr while process stayed alive"; fi
    awk -v s="$SD" 'BEGIN{exit !(s>0.02)}' || fail "Tier 1: screenshot is blank/uniform (stddev=$SD): no visible window"
    timeout 20 wineserver -k >/dev/null 2>&1; wait "$T1_PID" 2>/dev/null; T1_EXIT=$?
  else
    wait "$T1_PID" 2>/dev/null; T1_EXIT=$?
    T1_STATE="exited_early_${alive_for}s_code_$T1_EXIT"
    block "Tier 1: process exited after ${alive_for}s with code $T1_EXIT: $(tail_err "$OUT/tier1.stderr" | head -3 | tr '\n' ' ')"
  fi
  timeout 20 wineserver -w >/dev/null 2>&1
fi

# ---------- Tier 2: programmatic smoke harness at 100% and 150% ----------
declare -A H_EXIT H_OUTCOME H_LAST H_SCALE
for pct in 100 150; do
  [ "$STATUS" = "BLOCKED_UNSUPPORTED_RUNTIME" ] && break
  over_deadline && { fail "deadline reached before harness@${pct}%"; break; }
  dpi=$([ "$pct" = 100 ] && echo 96 || echo 144)
  wine reg add 'HKCU\Software\Wine\Fonts' /v LogPixels /t REG_DWORD /d "$dpi" /f >/dev/null 2>&1
  wine reg add 'HKCU\Control Panel\Desktop' /v LogPixels /t REG_DWORD /d "$dpi" /f >/dev/null 2>&1
  hout="$OUT/harness-$pct"; mkdir -p "$hout"
  log "Tier 2: harness @ ${pct}% (LogPixels=$dpi)"
  timeout 150 wine "$SMOKE_EXE" --demo --out "$(winpath "$hout")" --timeout-seconds 100 > "$hout/stdout.log" 2> "$hout/stderr.log"
  H_EXIT[$pct]=$?
  timeout 20 wineserver -k >/dev/null 2>&1; timeout 20 wineserver -w >/dev/null 2>&1
  if [ -f "$hout/result.json" ]; then
    H_OUTCOME[$pct]=$(python3 -c "import json,sys;d=json.load(open('$hout/result.json'));print(d['outcome'])")
    H_LAST[$pct]=$(python3 -c "import json,sys;d=json.load(open('$hout/result.json'));print(d['lastPhase'])")
    H_SCALE[$pct]=$(python3 -c "import json;d=json.load(open('$hout/result.json'));print(next((c['detail'] for c in d['checks'] if c['id']=='P9.scale'),'n/a'))")
  else
    H_OUTCOME[$pct]="NO_RESULT"; H_LAST[$pct]="none"; H_SCALE[$pct]="n/a"
  fi
  log "Tier 2 @${pct}%: exit=${H_EXIT[$pct]} outcome=${H_OUTCOME[$pct]} lastPhase=${H_LAST[$pct]}"
  reached=$(python3 - "$hout/result.json" <<'PY'
import json,sys
try: d=json.load(open(sys.argv[1]))
except Exception: print("no"); sys.exit()
print("yes" if any(c["id"]=="P2.window" and c["status"]=="PASS" for c in d["checks"]) else "no")
PY
)
  # A "150%" run that quietly stayed at 100% would claim scaling coverage that never happened.
  want="dpiScale=$([ "$pct" = 100 ] && echo 1.00 || echo 1.50)"
  if [ "${H_OUTCOME[$pct]}" = "PASS" ] && [[ "${H_SCALE[$pct]}" != "$want"* ]]; then fail "harness@${pct}%: ran at ${H_SCALE[$pct]}, not $want"; fi
  if [ "${H_OUTCOME[$pct]}" = "PASS" ] && [ "${H_EXIT[$pct]}" = 0 ]; then :
  elif [ "$reached" = "yes" ]; then fail "harness@${pct}%: checks failed (exit ${H_EXIT[$pct]}, last ${H_LAST[$pct]})"
  else block "harness@${pct}%: WPF/main window never came up (exit ${H_EXIT[$pct]}, outcome ${H_OUTCOME[$pct]}, last ${H_LAST[$pct]}): $(tail_err "$hout/stderr.log" | head -3 | tr '\n' ' ')"
  fi
done

# ---------- Tier 3 (optional): real composed API, only when GOLDTECH_WINE_API_BASE / _USER / _PASSWORD / _CERT are set ----------
# The published harness approves no API origins, so GOLDTECH_WINE_API_BASE must be a loopback address.
# EXPERIMENTAL and reported separately: it never changes the baseline verdict. The server certificate is a throwaway self-signed one that is
# imported into THIS run's isolated prefix (harness-only opt-in); the product's TLS validation is untouched. Credentials come from the
# environment and are never logged or written to the output.
T3_OUTCOME="not_run"
if [ -n "${GOLDTECH_WINE_API_BASE:-}" ] && [ -n "${GOLDTECH_WINE_USER:-}" ] && [ -n "${GOLDTECH_WINE_PASSWORD:-}" ] && [ -n "${GOLDTECH_WINE_CERT:-}" ] && [ "$STATUS" != "BLOCKED_UNSUPPORTED_RUNTIME" ] && ! over_deadline; then
  wine reg add 'HKCU\Software\Wine\Fonts' /v LogPixels /t REG_DWORD /d 96 /f >/dev/null 2>&1
  rout="$OUT/harness-real"; mkdir -p "$rout"
  log "Tier 3: real-API harness @ 100% against the composed backend (credentials from environment, not logged)"
  GOLDTECH_API_BASE="$GOLDTECH_WINE_API_BASE" GOLDTECH_SMOKE_USER="$GOLDTECH_WINE_USER" GOLDTECH_SMOKE_PASSWORD="$GOLDTECH_WINE_PASSWORD" \
    GOLDTECH_SMOKE_ALLOW_TRUST_IMPORT=1 \
    timeout 200 wine "$SMOKE_EXE" --real --trust-cert "$(winpath "$GOLDTECH_WINE_CERT")" --out "$(winpath "$rout")" --timeout-seconds 150 > "$rout/stdout.log" 2> "$rout/stderr.log"
  t3exit=$?
  timeout 20 wineserver -k >/dev/null 2>&1; timeout 20 wineserver -w >/dev/null 2>&1
  if [ -f "$rout/result.json" ]; then
    T3_OUTCOME=$(python3 -c "import json;d=json.load(open('$rout/result.json'));print(d['outcome'])")
  else
    T3_OUTCOME="NO_RESULT"
  fi
  log "Tier 3 (experimental, separate from the verdict): exit=$t3exit outcome=$T3_OUTCOME"
fi

# ---------- verdict ----------
trap - EXIT; cleanup
T3_OUTCOME="$T3_OUTCOME" python3 - "$OUT" "$STATUS" "$REASON" "$T1_STATE" <<'PY'
import json,sys,os
out,status,reason,t1=sys.argv[1:5]
h={}
for pct in ("100","150"):
    p=os.path.join(out,f"harness-{pct}","result.json")
    if os.path.exists(p):
        d=json.load(open(p)); h[pct]={"outcome":d["outcome"],"lastPhase":d["lastPhase"],"failed":[c["id"] for c in d["checks"] if c["status"]=="FAIL"],"dpi":next((c["detail"] for c in d["checks"] if c["id"]=="P9.scale"),None)}
json.dump({"verdict":status,"reason":reason,"tier1":t1,"harness":h,"tier3RealApi":os.environ.get("T3_OUTCOME","not_run"),
 "experimental":True,"nativeWindowsStatus":"NATIVE_WINDOWS_UI_UNVERIFIED",
 "note":"Wine is not a supported WPF/.NET 10 runtime; this result never verifies native Windows UI."},open(os.path.join(out,"result.json"),"w"),indent=2)
PY
echo "$STATUS" > "$OUT/verdict.txt"
log "WINE_VERDICT=$STATUS  (native Windows UI status remains NATIVE_WINDOWS_UI_UNVERIFIED)"
echo "WINE_VERDICT=$STATUS"; echo "OUT=$OUT"
