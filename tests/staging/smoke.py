"""Real HTTPS cookie/CSRF and native-session smoke. Synthetic credentials via environment."""
import argparse
import http.cookiejar
import json
import os
import ssl
import urllib.error
import urllib.request
import uuid


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--origin', required=True)
    parser.add_argument('--ca', required=True)
    args = parser.parse_args()
    if not args.origin.startswith('https://'):
        raise ValueError('An HTTPS origin is required')
    jar = http.cookiejar.CookieJar()
    client = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar),
        urllib.request.HTTPSHandler(context=ssl.create_default_context(cafile=args.ca)))

    def request(path, body=None, headers=None, expected=200):
        merged = {'Origin': args.origin, **(headers or {})}
        payload = None if body is None else json.dumps(body).encode()
        if payload is not None:
            merged['Content-Type'] = 'application/json'
        req = urllib.request.Request(args.origin + path, payload, merged)
        try:
            response = client.open(req, timeout=15)
        except urllib.error.HTTPError as error:
            response = error
        assert response.status == expected, f'{path}: expected {expected}, received {response.status}'
        data = response.read()
        return json.loads(data) if data else None

    request('/api/v1/auth/me', headers={'Host': 'untrusted.invalid'}, expected=421)

    credentials = {'username': os.environ['GOLDTECH_PILOT_USERNAME'],
        'password': os.environ['GOLDTECH_PILOT_PASSWORD'], 'useCookies': True}
    request('/api/v1/auth/me', expected=401)
    request('/api/v1/auth/login', credentials)
    session_cookie = next(c for c in jar if c.name == '__Host-Goldtech')
    assert session_cookie.secure and session_cookie.path == '/'
    assert session_cookie.has_nonstandard_attr('HttpOnly') or session_cookie.has_nonstandard_attr('httponly')
    assert str(session_cookie.get_nonstandard_attr('SameSite') or session_cookie.get_nonstandard_attr('samesite')).lower() == 'strict'
    request('/api/v1/auth/me')
    token = request('/api/v1/auth/csrf')['token']
    ticket = {'title': 'Synthetic staging smoke', 'description': 'Synthetic connectivity verification only'}
    request('/api/v1/tickets', ticket, expected=400)
    created = request('/api/v1/tickets', ticket,
        {'X-CSRF-TOKEN': token, 'Idempotency-Key': str(uuid.uuid4())}, expected=201)
    request('/api/v1/tickets/' + created['id'])
    request('/api/v1/auth/logout', {}, {'X-CSRF-TOKEN': token}, expected=204)
    request('/api/v1/auth/me', expected=401)
    credentials['useCookies'] = False
    native = request('/api/v1/auth/login', credentials)
    bearer = {'Authorization': 'Bearer ' + native['accessToken']}
    request('/api/v1/auth/me', headers=bearer)
    request('/api/v1/auth/logout', {}, bearer, expected=204)
    request('/api/v1/auth/me', headers=bearer, expected=401)
    request('/api/v1/auth/login', {**credentials, 'useCookies': True},
        {'Origin': 'https://untrusted.example'}, expected=403)
    print('PASS real HTTPS cookie flags, login, CSRF, ticket create/read, session restoration, logout, bearer revocation, wrong-origin rejection')


if __name__ == '__main__':
    main()
