#!/usr/bin/env python3
"""Capture synthetic responses from an explicitly disposable local HTTPS API."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import ssl
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request
from ci_safety import validate_test_database


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--base-url', required=True)
    parser.add_argument('--ca', required=True)
    parser.add_argument('--credentials', required=True, help='Ignored local synthetic account JSON; never committed')
    parser.add_argument('--output', default='docs/api/generated/runtime-fixtures.json')
    args = parser.parse_args()
    url = urllib.parse.urlsplit(args.base_url)
    if url.scheme != 'https' or url.hostname not in ('localhost', '127.0.0.1') or url.username or url.path not in ('', '/') or url.query or url.fragment:
        parser.error('Explicit loopback HTTPS origin required')
    validate_test_database(os.environ.get('ConnectionStrings__Database', ''))
    credentials = json.loads(Path(args.credentials).read_text())
    if credentials.get('synthetic') is not True:
        parser.error('Synthetic accounts only')
    context = ssl.create_default_context(cafile=args.ca)
    records, tokens, identities = [], {}, {}

    def send(role, method, path, body=None, etag=None, expected=200, capture=True, key=None):
        headers = {'Content-Type': 'application/json'}
        if role in tokens:
            headers['Authorization'] = 'Bearer ' + tokens[role]
        if method == 'POST' and not path.startswith('/api/v1/auth/'):
            headers['Idempotency-Key'] = key or f'fixture-{len(records) + 1:03d}'
        if etag:
            headers['If-Match'] = etag
        request = urllib.request.Request(args.base_url + path, data=None if body is None else json.dumps(body).encode(), headers=headers, method=method)
        try:
            response = urllib.request.urlopen(request, context=context, timeout=40)
        except urllib.error.HTTPError as error:
            response = error
        data = response.read()
        value = json.loads(data) if data else None
        if response.status != expected:
            raise RuntimeError(f'{method} {path}: expected {expected}, got {response.status}')
        if capture:
            safe_value = json.loads(json.dumps(value))
            if isinstance(safe_value, dict) and 'qrToken' in safe_value:
                safe_value['qrToken'] = '[redacted synthetic lookup identifier]'
            records.append({'actorRole': role, 'request': {'method': method, 'path': path, 'headers': {k:v for k,v in headers.items() if k != 'Authorization'}, 'body': body}, 'response': {'status': response.status, 'etag': response.headers.get('ETag'), 'body': safe_value}})
        return value, response.headers.get('ETag')

    for role, account in credentials['accounts'].items():
        login, _ = send(role, 'POST', '/api/v1/auth/login', account, capture=False)
        tokens[role] = login['accessToken']
        identity, _ = send(role, 'GET', '/api/v1/auth/me', capture=False)
        identities[role] = identity['id']
    try:
        contract, _ = send('Requester', 'GET', '/openapi/v1.json', capture=False)
        published = json.loads(Path('docs/api/openapi-v1.json').read_text())
        if contract != published:
            raise RuntimeError('Published contract differs from live API')
        ticket, tv = send('Requester', 'POST', '/api/v1/tickets', {'title':'Synthetic captured request','description':'PC-004 remains untested. Possible cable fault.','draftOrigin':{'sourceText':'PC-004 not tested. Possible cable fault.','reviewAccepted':True}}, expected=201)
        create_request = records[-1]['request']
        replay, _ = send('Requester', 'POST', '/api/v1/tickets', create_request['body'], expected=201, key=create_request['headers']['Idempotency-Key'])
        if replay != ticket:
            raise RuntimeError('Idempotent replay changed the captured ticket')
        tp = '/api/v1/tickets/' + ticket['id']
        send('ServiceStaff', 'GET', tp, expected=404)
        _, tv = send('Supervisor', 'POST', tp + '/assign', {'technicianId':identities['Technician']}, tv)
        _, tv = send('Technician', 'POST', tp + '/start', {}, tv)
        send('Technician', 'POST', tp + '/resolve', {'text':'Synthetic invalid premature resolution'}, tv, expected=409)
        send('Technician', 'POST', tp + '/diagnosis', {'diagnosis':'Synthetic cable discontinuity','evidence':'Synthetic controlled test observed an open circuit'}, tv, expected=400)
        _, tv = send('Technician', 'POST', tp + '/diagnosis', {'diagnosis':'Synthetic cable discontinuity','evidence':'Synthetic controlled test observed an open circuit','causeStatus':'ConfirmedCause','outcomeStatus':'VerifiedResolved'}, tv)
        _, tv = send('Technician', 'POST', tp + '/resolve', {'text':'Synthetic cable replacement recorded'}, tv)
        send('Requester', 'GET', tp + '/history?limit=10')
        send('Requester', 'GET', tp + '/diagnosis', expected=403)
        send('Technician', 'GET', tp + '/diagnosis')
        send('Requester', 'GET', tp + '/draft-origins')
        asset, av = send('AssetAdmin', 'POST', '/api/v1/assets', {'description':'Synthetic fixture laptop','specifications':'RAM 16GB','condition':'Not tested','location':'Synthetic lab'}, expected=201)
        ap = '/api/v1/assets/' + asset['id']
        _, av = send('Supervisor', 'POST', ap + '/technician-assignment', {'technicianId':identities['Technician']}, av)
        send('ServiceStaff', 'GET', ap, expected=404)
        _, av = send('Technician', 'POST', ap + '/inspections', {'observation':'Possible intermittent fault; not tested under load.','conditionObserved':'Further testing needed'}, av)
        _, av = send('Technician', 'POST', ap + '/component-changes', {'newComponent':{'category':'Memory','serialNumber':'SYNTH-MEM-01'},'slot':'DIMM1','notes':'Synthetic physical installation only'}, av)
        components, _ = send('Technician', 'GET', ap + '/components')
        old = components['items'][0]['installationId']
        _, av = send('Technician', 'POST', ap + '/component-changes', {'removedInstallationId':old,'newComponent':{'category':'Memory','serialNumber':'SYNTH-MEM-02'},'slot':'DIMM1','notes':'Synthetic replacement; original record retained'}, av)
        send('Technician', 'GET', ap + '/technical-report?limit=1')
        send('Technician', 'POST', ap + '/inspections', {'observation':'Stale synthetic write','conditionObserved':'Unknown'}, '"1"', expected=412)
        case, rv = send('ServiceStaff', 'POST', '/api/v1/product-service-cases', {'customerReference':'synthetic-customer','model':'Synthetic Mouse','serialNumber':'SYNTH-PRODUCT-01','reportedIssue':'Intermittent connection; no test performed.','intakeCondition':'No visible damage reported.'}, expected=201)
        rp = '/api/v1/product-service-cases/' + case['case']['id']
        send('Requester', 'GET', rp, expected=404)
        for role, op, body in [('Supervisor','assign',{'technicianId':identities['Technician']}),('Technician','start',{}),('Technician','assessment',{'findings':'Synthetic controlled test recorded.','evidence':'Synthetic connection observation.','disposition':'Further evaluation recommended'}),('Technician','complete',{})]:
            _, rv = send(role, 'POST', rp + '/' + op, body, rv)
        send('Technician', 'GET', rp + '/report')
        send('Technician','POST','/api/v1/ai/document-drafts',{'task':'draft_report_narrative','recordKind':'product_service_case','recordId':case['case']['id'],'sourceVersion':0,'language':'en'},expected=412)
        send('Requester','POST','/api/v1/ai/document-drafts',{'task':'draft_report_narrative','recordKind':'product_service_case','recordId':case['case']['id'],'sourceVersion':1,'language':'en'},expected=404)
        _, rv = send('ServiceStaff','POST',rp+'/release',{'recipientReference':'synthetic-recipient','externalApprovalReference':'synthetic-paper-reference'},rv)
        send('ServiceStaff','GET',rp+'/report')
        output = {'provenance':{'kind':'actual synthetic HTTPS API captures','redactedFields':['response.body.qrToken'],'sourceCommit':subprocess.check_output(['git','rev-parse','HEAD'],text=True).strip(),'schemaDigestSha256':hashlib.sha256(Path('docs/api/openapi-v1.json').read_bytes()).hexdigest(),'generatorSha256':hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),'generatedAtUnix':int(time.time()),'scope':'No successful inference, UI acceptance, physical signature or production approval is implied'},'exchanges':records}
        destination=Path(args.output);destination.parent.mkdir(parents=True,exist_ok=True);destination.write_text(json.dumps(output,indent=2)+'\n')
        print(f'Captured {len(records)} asserted exchanges; credentials and sessions excluded.')
    finally:
        for role in tokens:
            send(role,'POST','/api/v1/auth/logout',{},expected=204,capture=False)


if __name__ == '__main__':
    main()
