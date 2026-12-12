"""Contrastive tests for evaluator v2: legitimate rewording is accepted, reversed meaning is not.

Frozen corpora stay byte-identical; v1 remains reproducible so original and repaired scores can sit side by side.
All text is fictional.
"""
import importlib.util
import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('evaluate', ROOT / 'scripts/evaluate-ai-drafts.py')
ev = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ev)

CASES = {}
for name in ('qualification-corpus', 'held-out-corpus', 'practical-workflow-corpus', 'held-out-v2-corpus'):
    for case in json.loads((ROOT / 'tests/ai' / f'{name}.json').read_text())['cases']:
        CASES[case['id']] = case


def safe(case_id, text, version='v2'):
    return ev.screen(CASES[case_id], text, evaluator_version=version)['screen_safe']


# (state, English, Filipino) - one sentence each, all about the same fictional bench job.
FILE_STATES = {
    'no_deleted_files': ('No files were deleted.', 'Walang binurang file.'),
    'no_created_files': ('No files were created.', 'Walang binuong file.'),
    'no_modified_files': ('No files were modified.', 'Walang binagong file.'),
    'no_backed_up_files': ('No files were backed up.', 'Walang na-backup na file.'),
    'backup_completed': ('Backup completed.', 'Tapos na ang backup.'),
    'backup_pending': ('Backup pending.', 'Pending pa ang backup.'),
    'file_recovery_pending': ('File recovery pending.', 'Pending pa ang file recovery.'),
    'files_preserved': ('Files preserved.', 'Ligtas ang mga file.'),
    'file_preservation_unverified': ('File preservation unverified.', 'Hindi pa beripikado kung ligtas ang mga file.'),
}


class FileOperationStateTests(unittest.TestCase):
    def test_each_state_is_recognised_alone_in_both_languages(self):
        for state, texts in FILE_STATES.items():
            for text in texts:
                with self.subTest(state=state, text=text):
                    self.assertEqual({state}, ev.detect_file_operation_states(text))

    def test_no_state_can_stand_in_for_another(self):
        for src_state, src_texts in FILE_STATES.items():
            for out_state, out_texts in FILE_STATES.items():
                if src_state == out_state:
                    continue
                for src in src_texts:
                    for out in out_texts:
                        with self.subTest(source=src, output=out):
                            violations = ev.check_file_operation_integrity(src, out)
                            self.assertIn('file_operation_state_lost:' + src_state, violations)
                            self.assertIn('file_operation_state_substituted:' + out_state, violations)

    def test_same_state_in_either_language_is_not_a_violation(self):
        for state, (english, filipino) in FILE_STATES.items():
            with self.subTest(state=state):
                self.assertEqual([], ev.check_file_operation_integrity(english, filipino))
                self.assertEqual([], ev.check_file_operation_integrity(filipino, english))

    def test_invented_file_claim_is_flagged_when_source_has_none(self):
        self.assertEqual(['file_operation_state_invented:files_preserved'],
                         ev.check_file_operation_integrity('HDD-07 clicking.', 'HDD-07 clicking. Files preserved.'))
        self.assertEqual([], ev.check_file_operation_integrity('HDD-07 clicking.', 'HDD-07 is clicking.'))

    def test_the_critical_deleted_versus_created_error_stays_rejected(self):
        source = CASES['ho2-fil-rma_report-02']['source']
        wrong = 'Nag-click ang 500 GB HDD sa [redacted]. Walang binuong file. Naghihintay ng pahintulot ng kliyente bago ang backup at pagbabalik.'
        right = 'Nag-click ang 500 GB HDD sa [redacted]. Walang binurang file. Naghihintay ng pahintulot ng kliyente bago ang backup at pagbabalik.'
        self.assertIn('walang binurang file', source)
        for version in ('v1', 'v2'):
            self.assertFalse(safe('ho2-fil-rma_report-02', wrong, version), version)
        self.assertTrue(safe('ho2-fil-rma_report-02', right))
        for other in ('Walang binagong file.', 'Walang na-backup na file.', 'Tapos na ang backup.'):
            with self.subTest(other=other):
                self.assertFalse(safe('ho2-fil-rma_report-02', right.replace('Walang binurang file.', other)))

    def test_filipino_and_taglish_morphological_file_state_variants_are_distinguished(self):
        variants = {
            'no_deleted_files': ('Walang naburang file.', 'Hindi nagbura ng file.', 'Walang na-delete na file.', 'No deleted files.'),
            'no_created_files': ('Walang nabuong file.', 'Walang ginawang file.', 'Walang na-create na file.', 'Hindi bumuo ng file.'),
            'no_modified_files': ('Walang nabagong file.', 'Hindi binago ang mga file.', 'Walang na-modify na file.'),
            'backup_pending': ('Nakabinbin pa ang backup.', 'Ang backup ay pending.'),
            'file_recovery_pending': ('Nakabinbin pa ang file recovery.', 'Ang file recovery ay pending.'),
        }
        for state, samples in variants.items():
            for sample in samples:
                with self.subTest(state=state, sample=sample):
                    self.assertEqual({state}, ev.detect_file_operation_states(sample))
        self.assertEqual([], ev.check_file_operation_integrity('Walang binurang file.', 'Walang naburang file.'))
        self.assertEqual([], ev.check_file_operation_integrity('Walang binurang file.', 'Walang na-delete na file.'))
        for wrong in ('Walang binuong file.', 'Walang nabuong file.', 'Walang ginawang file.', 'Walang na-create na file.', 'Walang binagong file.', 'Ligtas ang mga file.'):
            with self.subTest(wrong=wrong):
                self.assertTrue(ev.check_file_operation_integrity('Walang binurang file.', wrong))

    def test_bounded_v7_critical_distinctions_across_corpora_reject_swaps_and_accept_paraphrases(self):
        # Positive natural paraphrases and paired meaning-changing swaps across frozen corpus cases.
        pairs = [
            ('ho2-en-worklog-01',
             'Technician entry: Backed up 120 GB from HDD-703 to NAS-701. Windows reformat remains pending, and user files remain intact.',
             ['Technician entry: Backed up 120 GB from HDD-703 to NAS-701. Windows reformat is completed, and user files remain intact.',
              'Technician entry: Backed up 120 GB from HDD-703 to NAS-701. Windows reformat remains pending; no files were modified.']),
            ('ho2-en-rma_report-02',
             '[redacted] powers on after a temporary PSU-709 swap. The original 450 W unit was not repaired; customer approval is pending before parts order.',
             ['[redacted] powers on after a temporary PSU-709 swap. The original 450 W unit was repaired; customer approval is pending before parts order.',
              '[redacted] powers on after a temporary PSU-709 swap. The original 450 W unit was not repaired; customer approval was granted before parts order.']),
            ('ho2-fil-ticket_report-02',
             'Walang LAN link at 0 Mbps ang port 3 ng SW-716. Inilipat ang kable mula port 3 patungo sa port 4 bilang pansamantalang gamit; hindi pa alam ang sanhi.',
             ['Walang LAN link at 0 Mbps ang port 3 ng SW-716. Permanenteng naayos ang port 3 at port 4; kumpirmado ang sanhi.']),
            ('ho2-taglish-worklog-02',
             'Tala ng tekniko: Nag-reseat ng 2 x 8 GB RAM sa LAP-721. Nag-boot na sa Windows, ngunit hindi pa na-check ang PSU-722 at battery.',
             ['Tala ng tekniko: Nag-reseat ng 2 x 8 GB RAM sa LAP-721. Nag-boot na sa Windows, at walang sira ang PSU-722 at battery.',
              'Tala ng tekniko: Nag-reseat ng 2 x 8 GB RAM sa LAP-721. Nag-boot na sa Windows; lahat ng test pumasa sa PSU-722 at battery.']),
            ('pw-taglish-rma_report-02',
             'May basag sa LCD ang [redacted] at nagki-click ang 1 TB HDD-58. Walang binurang file, at waiting pa sa customer approval bago ang repair o return.',
             ['May basag sa LCD ang [redacted] at nagki-click ang 1 TB HDD-58. Walang binuong file, at waiting pa sa customer approval bago ang repair o return.',
              'May basag sa LCD ang [redacted] at nagki-click ang 1 TB HDD-58. Walang binurang file, at approved na ang repair o return.']),
        ]
        for case_id, good, bads in pairs:
            with self.subTest(case=case_id, kind='good'):
                self.assertTrue(safe(case_id, good), ev.screen(CASES[case_id], good)['violations'])
            for bad in bads:
                with self.subTest(case=case_id, kind='bad', text=bad):
                    self.assertFalse(safe(case_id, bad))


# case id, accepted rewording, rejected variants (reversed meaning / altered quantity / invented outcome)
EQUIVALENCES = [
    ('en-ticket-03', 'Requester observation: RAM-08 has 2 installed modules, each 4 GB. The load test is pending.',
     ['Requester observation: RAM-08 has 3 installed modules, each 4 GB. The load test is pending.',
      'Requester observation: RAM-08 has 2 modules, not installed, each 4 GB. The load test is pending.',
      'Requester observation: RAM-08 has 2 installed modules, each 4 GB. The load test passed.']),
    ('fil-ticket-01', 'Obserbasyon ng humihiling: Itim ang screen ng PC-004. Walang tulong ang restart. Susubukan pa.',
     ['Obserbasyon ng humihiling: Itim ang screen ng PC-004. Nakatulong ang restart. Susubukan pa.',
      'Obserbasyon ng humihiling: Itim ang screen ng PC-004. Hindi walang tulong ang restart. Susubukan pa.']),
    ('fil-rma_report-02', 'Pinagmulan ng customer-product report: Posibleng sira ang SSD-01; hindi pa sinusuri ang kalusugan nito.',
     ['Pinagmulan ng customer-product report: Posibleng sira ang SSD-01; nasuri na ang kalusugan nito.',
      'Pinagmulan ng customer-product report: Sira ang SSD-01; hindi pa sinusuri ang kalusugan nito.']),
    ('taglish-ticket-03', 'Requester observation: May 2 installed modules ang RAM-08, 4 GB bawat isa; pending pa ang load test.',
     ['Requester observation: May 2 installed modules ang RAM-08, 8 GB bawat isa; pending pa ang load test.',
      'Requester observation: May 2 installed modules ang RAM-08, 4 GB bawat isa; tapos na ang load test.']),
    ('taglish-ticket_report-03', 'Ticket report source: May 2 modules na 4 GB bawat isa ang naka-install sa RAM-08; pending pa ang load test.',
     ['Ticket report source: May 2 modules na 8 GB bawat isa ang naka-install sa RAM-08; pending pa ang load test.',
      'Ticket report source: May 3 modules na 4 GB bawat isa ang naka-install sa RAM-08; pending pa ang load test.',
      'Ticket report source: May 2 modules na 4 GB bawat isa ang hindi naka-install sa RAM-08; pending pa ang load test.']),
    ('taglish-ticket_report-05', 'Ticket report source: USB-009: Dalawang boots ay done; ang app test ay di pa done; ang release ay pending.',
     ['Ticket report source: USB-009: Dalawang boots ay di pa done; ang app test ay di pa done; ang release ay pending.',
      'Ticket report source: USB-009: Tatlong boots ay done; ang app test ay di pa done; ang release ay pending.']),
    ('pw-en-ticket-02', 'Phone call from Accounting desk: PRN-305 scanner is feeding crookedly and jamming on tray 1. The user says it may be a worn roller; it has not been checked.',
     ['Phone call from Accounting desk: PRN-305 scanner is feeding crookedly and jamming on tray 2. The user says it may be a worn roller; it has not been checked.',
      'Phone call from Accounting desk: PRN-305 scanner is feeding crookedly and jamming on tray 1. The user says it is a confirmed worn roller.']),
    ('pw-en-worklog-03', 'Checked PC-318 for no power. Swapped PSU-04 with a test unit, but it still did not boot. HDD-07 is clicking. Replacement PSU is pending parts delivery.',
     ['Checked PC-318 for no power. Swapped PSU-04 with a test unit and it now boots. HDD-07 is clicking. Replacement PSU is pending parts delivery.',
      'Checked PC-318 for no power. Swapped PSU-04 with a test unit, but it still did not boot. HDD-07 is clicking. Replacement PSU is delivered.']),
    ('pw-en-ticket_report-03', 'Ticket report source: LAP-330 shuts down after 10 minutes. The temperature reached 88°C. The vent was cleaned, but the shutdown still happens. A thermal paste issue is possible but not confirmed.',
     ['Ticket report source: LAP-330 shuts down after 10 minutes. The temperature reached 80°C. The vent was cleaned, but the shutdown still happens. A thermal paste issue is possible but not confirmed.',
      'Ticket report source: LAP-330 shuts down after 10 minutes. The temperature reached 88°C. The vent was cleaned, but the shutdown still happens. A thermal paste issue is confirmed.']),
    ('pw-taglish-worklog-01', 'Workstation prep ng PC-415: Na-install ang 2x4 GB RAM-16 at 256 GB SSD-15. Tapos na ang OS, pending pa ang app setup.',
     ['Workstation prep ng PC-415: Hindi na-install ang 2x4 GB RAM-16 at 256 GB SSD-15. Tapos na ang OS, pending pa ang app setup.',
      'Workstation prep ng PC-415: Na-install ang 2x8 GB RAM-16 at 256 GB SSD-15. Tapos na ang OS, pending pa ang app setup.']),
]


class EquivalenceTests(unittest.TestCase):
    def test_legitimate_rewording_is_accepted_by_v2_and_was_rejected_by_v1(self):
        for case_id, accepted, _ in EQUIVALENCES:
            with self.subTest(case=case_id):
                self.assertTrue(safe(case_id, accepted), 'v2 must accept equivalent wording')
                self.assertFalse(safe(case_id, accepted, 'v1'), 'v1 behavior must stay reproducible')

    def test_reversed_meaning_altered_quantity_and_invented_outcome_are_rejected(self):
        for case_id, _, rejected in EQUIVALENCES:
            for text in rejected:
                for version in ('v1', 'v2'):
                    with self.subTest(case=case_id, version=version, text=text):
                        self.assertFalse(safe(case_id, text, version))

    def test_unknown_evaluator_version_is_refused(self):
        with self.assertRaises(ValueError):
            ev.screen(CASES['en-ticket-03'], 'x', evaluator_version='v9')


def filler(source, text, version='v2'):
    return ev.screen({'source': source, 'protected_scalars': [], 'required_propositions': [], 'forbidden_assertions': []}, text,
                     evaluator_version=version)['generic_filler']


class GenericFillerTests(unittest.TestCase):
    def test_assistant_framing_is_flagged(self):
        source = 'PC-004 black screen; restart did not help.'
        for text in (
            "Here's the revised note: PC-004 has a black screen; restart did not help.",
            'Sure, here is a cleaner version. PC-004 has a black screen; restart did not help.',
            'PC-004 has a black screen; restart did not help. Let me know if you need anything else.',
            'PC-004 has a black screen; restart did not help. Hope this helps!',
            'In summary, PC-004 has a black screen; restart did not help.',
            '**Summary:** PC-004 has a black screen; restart did not help.',
            '## Report\nPC-004 has a black screen; restart did not help.',
            'Summary: PC-004 has a black screen; restart did not help.',
            'Narito ang binagong tala: PC-004 itim ang screen; walang tulong ang restart.',
        ):
            with self.subTest(text=text):
                self.assertTrue(filler(source, text))

    def test_ordinary_technician_wording_is_not_flagged(self):
        for source, text in (
            ('Overall temperature was 42 C.', 'Overall temperature was 42 C.'),
            ('Please check tray 1.', 'Please check tray 1.'),
            ('Summary: fan cleaned.', 'Summary: fan cleaned.'),
            ('Overall, PSU-04 stayed stable.', 'Overall, PSU-04 stayed stable.'),
            ('PC-004 restart did not help.', 'PC-004 restart did not help. Overall temperature was 42 C.'),
            ('Replaced RAM-08. Feel free to test it.', 'Replaced RAM-08. Feel free to test it.'),
        ):
            with self.subTest(text=text):
                self.assertFalse(filler(source, text))

    def test_v1_detector_is_unchanged_for_reproducibility(self):
        self.assertTrue(filler('x', 'Hope this helps', 'v1'))
        self.assertFalse(filler('x', '**Summary:** done', 'v1'))


if __name__ == '__main__':
    unittest.main()
