import hashlib
import importlib.util
import io
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch
from urllib.error import HTTPError
import zipfile

spec = importlib.util.spec_from_file_location('release', Path(__file__).parents[1] / 'release.py')
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)

SHA = 'a' * 40
TEAM = 'team_reviewed'
PROJECT = 'prj_reviewed'
DEPLOYMENT = 'dpl_reviewed'
SAFE_PROJECT = dict(id=PROJECT, accountId=TEAM, name='goldtech-showcase',
                    ssoProtection=dict(deploymentType='preview'))
ENV = dict(VERCEL_PROJECT_ID=PROJECT, VERCEL_TEAM_ID=TEAM,
           VERCEL_TOKEN='synthetic-token', GITHUB_RUN_ID='1')


class VercelTests(unittest.TestCase):
    def test_project_protection_required_before_any_deployment_request(self):
        for unsafe in (dict(ssoProtection=None), dict(accountId='team_other'), dict(link={'type': 'github'}),
                       dict(buildCommand='echo unwanted'), dict(protectionBypass={'test': {}})):
            with self.subTest(unsafe=unsafe), patch.dict('os.environ', ENV), \
                    patch.object(release, 'gate'), patch.object(release, 'request', return_value=SAFE_PROJECT | unsafe) as network:
                with tempfile.TemporaryDirectory() as folder:
                    artifact = self.package(Path(folder))
                    with self.assertRaises(ValueError):
                        release.deploy(SimpleNamespace(provider='vercel', sha=SHA, artifact=str(artifact)))
                network.assert_called_once_with(f'https://api.vercel.com/v9/projects/{PROJECT}?teamId={TEAM}',
                                                'synthetic-token')

    def test_protected_preview_binds_project_artifact_and_source(self):
        with tempfile.TemporaryDirectory() as folder:
            artifact = self.package(Path(folder))
            digest = hashlib.sha256(artifact.read_bytes()).hexdigest()
            deployed = dict(id=DEPLOYMENT, projectId=PROJECT, target=None, readyState='READY',
                            url='goldtech-preview.vercel.app', meta=dict(sourceSha=SHA, artifactSha256=digest))
            protected = HTTPError('https://goldtech-preview.vercel.app/', 401, 'Preview requires login', {}, None)
            with patch.dict('os.environ', ENV), patch.object(release, 'gate') as gate, \
                    patch('pathlib.Path.write_text') as provenance, \
                    patch.object(release, 'request', side_effect=[SAFE_PROJECT, dict(id=DEPLOYMENT), deployed, protected]) as network:
                release.deploy(SimpleNamespace(provider='vercel', sha=SHA, artifact=str(artifact)))
            gate.assert_called_once_with(SHA)
            create = network.call_args_list[1]
            self.assertEqual(f'https://api.vercel.com/v13/deployments?teamId={TEAM}', create.args[0])
            self.assertEqual(release.ARTIFACT_UPLOAD_TIMEOUT_SECONDS, create.kwargs['timeout'])
            body = create.kwargs['data']
            self.assertEqual(PROJECT, body['project'])
            self.assertEqual(deployed['meta'], body['meta'])
            self.assertNotIn('target', body)
            self.assertNotIn('gitSource', body)
            self.assertEqual({'index.html', 'vercel.json'}, {file['file'] for file in body['files']})
            self.assertEqual(('https://goldtech-preview.vercel.app/',), network.call_args.args)
            self.assertIn('preview_protection_verified', provenance.call_args.args[0])

    def test_preview_refuses_aliases_or_wrong_provenance_or_target(self):
        digest = 'e' * 64
        ready = dict(id=DEPLOYMENT, projectId=PROJECT, target=None, readyState='READY',
                     url='goldtech-preview.vercel.app', meta=dict(sourceSha=SHA, artifactSha256=digest))
        self.assertEqual('https://goldtech-preview.vercel.app',
                         release.validate_vercel_deployment(ready, DEPLOYMENT, PROJECT, SHA, digest))
        for mismatch in (dict(id='dpl_other'), dict(projectId='prj_other'), dict(target='production'),
                         dict(url='vercel.app.evil.test'), dict(url='evil.test@a.vercel.app'),
                         dict(url='a.vercel.app/Foo'), dict(meta=dict(sourceSha=SHA)),
                         dict(readyState='ERROR')):
            with self.subTest(mismatch=mismatch), self.assertRaises(ValueError):
                release.validate_vercel_deployment(ready | mismatch, DEPLOYMENT, PROJECT, SHA, digest)

    def test_packaged_preview_accepts_only_static_assets(self):
        for member in ('../other.html', 'api/index.js', '.env', 'package.json', 'vercel.json', 'assets/debug.js.map'):
            with self.subTest(member=member):
                data = io.BytesIO()
                with zipfile.ZipFile(data, 'w') as archive:
                    archive.writestr('index.html', 'Synthetic landing')
                    archive.writestr(member, 'unreviewed')
                with self.assertRaises(ValueError):
                    release.vercel_files(data.getvalue())

    def test_protection_probe_rejects_public_success(self):
        with patch.object(release, 'request', return_value=b'public'):
            with self.assertRaisesRegex(ValueError, 'publicly'):
                release.require_preview_protection('https://goldtech-preview.vercel.app')

    @staticmethod
    def package(folder):
        source = folder / 'dist'
        source.mkdir()
        (source / 'index.html').write_text('Synthetic landing')
        artifact = folder / 'landing.zip'
        release.package(source, artifact)
        artifact.with_suffix('.zip.sha256').write_text(hashlib.sha256(artifact.read_bytes()).hexdigest())
        return artifact
