"""Validate rendered Compose without printing credentials or resolved configuration."""
import json
import os
from pathlib import Path
import re
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[2]

class ComposePolicy(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        env_file = os.environ.get('STAGING_TEST_ENV')
        if not env_file:
            raise RuntimeError('Set STAGING_TEST_ENV to an operator-owned synthetic environment file')
        args = ['docker', 'compose', '--env-file', env_file, '-f',
                str(ROOT / 'infra/staging/compose.yaml')]
        cls.config = cls.render(args)
        cls.tls_config = cls.render(args + ['-f', str(ROOT / 'infra/staging/compose.local-tls.yaml')])

    @staticmethod
    def render(args):
        result = subprocess.run(args + ['config', '--format', 'json'],
                                capture_output=True, text=True, check=True)
        return json.loads(result.stdout)

    def test_only_loopback_gateway_is_published(self):
        ports = [(name, p) for name, service in self.config['services'].items() for p in service.get('ports', [])]
        self.assertEqual(1, len(ports))
        name, port = ports[0]
        self.assertEqual(('gateway', '127.0.0.1', '3000'), (name, port['host_ip'], port['published']))

    def test_no_privilege_or_socket_and_bounded_resources(self):
        for service in self.config['services'].values():
            self.assertFalse(service.get('privileged', False))
            self.assertNotEqual('host', service.get('network_mode'))
            self.assertGreater(int(service.get('mem_limit', 0)), 0)
            self.assertIn('ALL', service['cap_drop'])
            self.assertIn('no-new-privileges:true', service['security_opt'])
            self.assertIn('max-size', service['logging']['options'])
            for volume in service.get('volumes', []):
                self.assertNotIn('docker.sock', volume['target'])

    def test_tls_initializer_uses_patched_gateway_base_with_scoped_permissions(self):
        services = self.tls_config['services']
        initializer = services['tls-init']
        self.assertEqual(services['gateway']['build'], initializer.get('build'))
        self.assertEqual('none', initializer['network_mode'])
        self.assertEqual(['ALL'], initializer['cap_drop'])
        self.assertEqual(['CHOWN'], initializer['cap_add'])
        self.assertEqual(['chown', '1000:1000', '/data'], initializer['command'])

    def test_health_proxy_replaces_client_forwarding_headers(self):
        routes = (ROOT / 'infra/staging/routes.caddy').read_text()
        match = re.search(r'handle /health/\* \{(.*?)\n\s*\}', routes, re.DOTALL)
        self.assertIsNotNone(match)
        proxy = match.group(1)
        for directive in ('header_up -Forwarded',
                          'header_up X-Forwarded-For {remote_host}',
                          'header_up -X-Forwarded-Port', 'header_up -X-Correlation-ID',
                          'header_up X-Forwarded-Proto https',
                          'header_up X-Forwarded-Host {$STAGING_HOST}',
                          'header_up Host {$STAGING_HOST}'):
            with self.subTest(directive=directive):
                self.assertIn(directive, proxy)
        self.assertNotIn('header_up -X-Forwarded-For', proxy)

    def test_api_proxy_sets_authoritative_forwarded_for_and_gateway_emits_security_headers(self):
        routes = (ROOT / 'infra/staging/routes.caddy').read_text()
        api_match = re.search(r'handle /api/\* \{(.*?)\n\s*\}', routes, re.DOTALL)
        self.assertIsNotNone(api_match)
        api_proxy = api_match.group(1)
        for directive in ('header_up -Forwarded',
                          'header_up X-Forwarded-For {remote_host}',
                          'header_up X-Forwarded-Proto https',
                          'header_up X-Forwarded-Host {$STAGING_HOST}'):
            with self.subTest(directive=directive):
                self.assertIn(directive, api_proxy)
        self.assertNotIn('header_up -X-Forwarded-For', api_proxy)
        for header_line in (
            '?X-Frame-Options DENY',
            '?Permissions-Policy "camera=(), microphone=(), geolocation=()"',
            '?Cache-Control no-store',
            'header ?Content-Security-Policy "default-src \'none\'; frame-ancestors \'none\'"',
            "frame-ancestors 'none'",
        ):
            with self.subTest(header_line=header_line):
                self.assertIn(header_line, routes)

    def test_database_is_internal_and_migrations_explicit(self):
        self.assertTrue(self.config['networks']['database']['internal'])
        self.assertEqual({'database'}, set(self.config['services']['postgres']['networks']))
        self.assertIn('pgdata', self.config['volumes'])
        self.assertEqual('service_healthy', self.config['services']['gateway']['depends_on']['api']['condition'])

if __name__ == '__main__':
    unittest.main()
