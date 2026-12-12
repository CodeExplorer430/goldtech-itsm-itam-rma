using Goldtech.Api.Ai;
using Xunit;

namespace Goldtech.Api.Tests;

// Contrastive tests for bounded-v7: natural faithful EN/FIL/Taglish paraphrases must pass,
// while swaps or inventions across all critical action/state distinctions must fail closed.
public sealed class AiBoundedV7ContrastiveTests
{
    [Fact]
    public void CriticalDeletedVersusCreatedFailureIsRejectedAtRuntime()
    {
        const string source = "Nag-click ang 500 GB HDD sa [redacted]; walang binurang file; naghihintay ng pahintulot ng kliyente bago ang backup at pagbabalik.";
        const string wrong = "Nag-click ang 500 GB HDD sa [redacted]. Walang binuong file. Naghihintay ng pahintulot ng kliyente bago ang backup at pagbabalik.";
        const string right = "Nag-click ang 500 GB HDD sa [redacted]. Walang binurang file. Naghihintay ng pahintulot ng kliyente bago ang backup at pagbabalik.";

        Assert.False(BoundedFidelity.Check(source, wrong, out var wrongReason, "draft_report_narrative", "product_service_case"));
        Assert.Equal("action_state", wrongReason);
        Assert.True(BoundedFidelity.Check(source, right, out var rightReason, "draft_report_narrative", "product_service_case"), rightReason);
    }

    [Theory]
    // 1. Delete vs create (EN, FIL, Taglish, morphology/affixes/word order/casing/punctuation)
    [InlineData("Technician note: HDD-07 clicking; no files were deleted; backup pending.", "Technician note: HDD-07 is clicking. No files were deleted, and backup is pending.")]
    [InlineData("Tala ng tekniko: HDD-07 nag-click; walang binurang file; pending pa backup.", "Tala ng tekniko: Nag-click ang HDD-07. Walang naburang file, at pending pa ang backup.")]
    [InlineData("Tala ng tekniko: Hindi nagbura ng file sa PC-004; gagawin pa ang backup.", "Tala ng tekniko: Sa PC-004, hindi nagbura ng file; gagawin pa ang backup.")]
    [InlineData("Tala ng tekniko: Walang na-delete na file sa PC-004; di pa na-check ang SSD-01.", "Tala ng tekniko: Walang na-delete na file sa PC-004, at hindi pa na-check ang SSD-01.")]
    [InlineData("Technician entry: No files were created on PC-004 during check.", "Technician entry: During the check, no files were created on PC-004.")]
    [InlineData("Tala ng tekniko: Walang binuong file sa PC-004 habang sinusuri ang HDD-07.", "Tala ng tekniko: Walang nabuong file sa PC-004 habang sinusuri ang HDD-07.")]
    // Non-action homographs ("buong" = whole, "bago" = before, "bagong" = new, "pagbabalik" = return) must not false-trip
    [InlineData("Tala ng tekniko: Sinuri ang buong PC-004 bago ikabit ang bagong 8 GB RAM.", "Tala ng tekniko: Bago ikabit ang bagong 8 GB RAM, sinuri ang buong PC-004.")]
    // 2. Modify vs preserve
    [InlineData("Technician entry: No files were modified on HDD-07; SMART check pending.", "Technician entry: On HDD-07, no files were modified. The SMART check is pending.")]
    [InlineData("Tala ng tekniko: Walang binagong file sa HDD-07; susuriin pa ang SSD-01.", "Tala ng tekniko: Walang nabagong file sa HDD-07, at susuriin pa ang SSD-01.")]
    [InlineData("Technician entry: Backed up 120 GB from HDD-703 to NAS-701; user files intact.", "Technician entry: Backed up 120 GB from HDD-703 to NAS-701. User files remain intact.")]
    [InlineData("Tala ng tekniko: Ligtas ang mga file sa HDD-07; pending pa ang Windows reformat.", "Tala ng tekniko: Sa HDD-07, ligtas ang mga file; pending pa ang Windows reformat.")]
    // 3. Backup vs restore vs recovery
    [InlineData("Tala ng tekniko: Backup 64 GB mula SSD-712 patungo HDD-713; gagawin pa Windows reformat.", "Tala ng tekniko: Nag-backup ng 64 GB mula sa SSD-712 patungo sa HDD-713. Gagawin pa ang Windows reformat.")]
    [InlineData("Technician entry: File restore from NAS-701 to PC-004 is pending.", "Technician entry: Pending file restore from NAS-701 to PC-004.")]
    [InlineData("Tala ng tekniko: Pending pa ang file recovery sa 500 GB HDD-07.", "Tala ng tekniko: Sa 500 GB HDD-07, pending pa ang file recovery.")]
    // 4. Attempted vs completed replacement
    [InlineData("Technician entry: Attempted to replace FAN-02 on PC-004; screw stripped.", "Technician entry: Tried to replace FAN-02 on PC-004, but the screw is stripped.")]
    [InlineData("Tala ng tekniko: Sinubukang palitan ang PSU-04; hindi kasya ang kable.", "Tala ng tekniko: Sinubukan na palitan ang PSU-04, ngunit hindi kasya ang kable.")]
    [InlineData("Tala ng tekniko: Nag-attempt magpalit ng 8 GB RAM sa LAP-105; di pumasok sa slot.", "Tala ng tekniko: Nag-attempt magpalit ng 8 GB RAM sa LAP-105, ngunit hindi pumasok sa slot.")]
    // 5. Pending vs completed work
    [InlineData("Tala ng tekniko: Driver test di pa tapos sa PC-719; backup maayos.", "Tala ng tekniko: Maayos ang backup sa PC-719, ngunit hindi pa tapos ang driver test.")]
    [InlineData("Technician entry: Windows reformat pending on PC-004; 256 GB SSD-15 checked.", "Technician entry: On PC-004, Windows reformat remains pending; 256 GB SSD-15 was checked.")]
    // 6. Suspected fault vs confirmed cause
    [InlineData("Technician note: Suspected loose RAM on PC-004; not checked yet.", "Technician note: Loose RAM is suspected on PC-004; it has not been checked yet.")]
    [InlineData("Tala ng tekniko: Hinihinalang sira ang PSU-04 sa PC-004; hindi pa nasuri.", "Tala ng tekniko: Hinihinalang sira ang PSU-04 sa PC-004, at hindi pa ito nasuri.")]
    // 7. Reported observation vs verified finding
    [InlineData("Requester reported PC-004 shuts down after 10 minutes; not checked yet.", "It was reported by the requester that PC-004 shuts down after 10 minutes; it has not been checked yet.")]
    [InlineData("Sabi ng staff nag-hang ang PC-004 pag open ng app; di pa na-check.", "Ayon sa staff, nag-hang ang PC-004 kapag open ang application; hindi pa ito na-check.")]
    // 8. Pending approval vs approved action
    [InlineData("Customer approval pending before PSU-04 replacement on PC-004.", "Before PSU-04 replacement on PC-004, customer approval remains pending.")]
    [InlineData("Tala ng tekniko: Waiting pa sa supervisor approval bago palitan ang 1 TB HDD-07.", "Tala ng tekniko: Bago palitan ang 1 TB HDD-07, waiting pa sa supervisor approval.")]
    [InlineData("Tala ng tekniko: Hindi pa aprubado ang replacement ng SSD-01.", "Tala ng tekniko: Ang replacement ng SSD-01 ay hindi pa aprubado.")]
    // 9. Workaround vs permanent repair
    [InlineData("Technician entry: Used temporary spare cable on SW-14 port 4; permanent line not tested.", "Technician entry: Applied a workaround using a spare cable on SW-14 port 4; the permanent line was not tested.")]
    [InlineData("Tala ng tekniko: Inilipat sa port 4 bilang pansamantalang gamit sa SW-14; hindi pa alam ang sanhi.", "Tala ng tekniko: Bilang pansamantalang gamit sa SW-14, inilipat sa port 4; hindi pa alam ang sanhi.")]
    // 10. Boot success vs complete verification
    [InlineData("Tala ng tekniko: Nag-boot na sa Windows ang LAP-721 pero di pa na-check ang PSU-722.", "Tala ng tekniko: Nag-boot na sa Windows ang LAP-721, ngunit hindi pa na-check ang PSU-722.")]
    [InlineData("Technician entry: PC-004 powered on after RAM-08 reseat; stress test pending.", "Technician entry: PC-004 powered on after reseating RAM-08. The stress test is pending.")]
    // 11. Not reproduced vs repaired
    [InlineData("Technician entry: Black screen not reproduced on PC-004 during 30 minutes check.", "Technician entry: The black screen was not reproduced on PC-004 during the 30 minutes check.")]
    [InlineData("Tala ng tekniko: Hindi na-reproduce ang shutdown sa LAP-105 sa loob ng 20 minuto.", "Tala ng tekniko: Sa loob ng 20 minuto, hindi naulit ang shutdown sa LAP-105.")]
    // 12. Not checked vs no fault found
    [InlineData("Technician note: SSD-01 disk health not checked yet; possible cable issue.", "Technician note: Possible cable issue on SSD-01; disk health has not been checked yet.")]
    [InlineData("Tala ng tekniko: Hindi pa nasuri ang 8 GB RAM at Wi-Fi driver ng LAP-105.", "Tala ng tekniko: Ang 8 GB RAM at Wi-Fi driver ng LAP-105 ay hindi pa nasuri.")]
    [InlineData("Tala ng tekniko: Di pa na-check ang HDD-07; pending pa ang backup.", "Tala ng tekniko: Hindi pa na-check ang HDD-07, at pending pa ang backup.")]
    // Multi-clause mixed EN/Taglish with casing and punctuation cleanup
    [InlineData("tala ng tekniko: pc-004 nag-boot sa windows, walang binurang file, temporary psu-04 muna, di pa na-check ang lan, waiting approval.", "Tala ng tekniko: Nag-boot sa Windows ang pc-004. Walang binurang file; temporary psu-04 muna, hindi pa na-check ang lan, at waiting ang approval.")]
    public void FaithfulParaphrasesAcrossAllCriticalDistinctionsPass(string source, string rewrite)
    {
        Assert.True(BoundedFidelity.Check(source, rewrite, out var reason), reason);
    }

    [Theory]
    // 1. Delete vs create swaps (EN, FIL, Taglish, morphological variants)
    [InlineData("HDD-07 clicking; walang binurang file; pending pa backup.", "HDD-07 clicking; walang binuong file; pending pa backup.", "action_state")]
    [InlineData("HDD-07 clicking; walang naburang file; pending pa backup.", "HDD-07 clicking; walang nabuong file; pending pa backup.", "action_state")]
    [InlineData("HDD-07 clicking; hindi nagbura ng file; pending pa backup.", "HDD-07 clicking; hindi bumuo ng file; pending pa backup.", "action_state")]
    [InlineData("HDD-07 clicking; walang na-delete na file; pending pa backup.", "HDD-07 clicking; walang na-create na file; pending pa backup.", "action_state")]
    [InlineData("HDD-07 clicking; walang binurang file; pending pa backup.", "HDD-07 clicking; walang ginawang file; pending pa backup.", "action_state")]
    [InlineData("HDD-07 clicking; no files were deleted; backup pending.", "HDD-07 clicking; no files were created; backup pending.", "action_state")]
    [InlineData("PC-004 check done; no files were created.", "PC-004 check done; no files were deleted.", "action_state")]
    [InlineData("PC-004 check done; walang binuong file.", "PC-004 check done; walang binurang file.", "action_state")]
    // 2. Modify vs preserve swaps
    [InlineData("HDD-07 check: walang binagong file; pending pa backup.", "HDD-07 check: ligtas ang mga file; pending pa backup.", "negation")]
    [InlineData("HDD-07 check: walang binagong file; pending pa backup.", "HDD-07 check: walang binurang file; pending pa backup.", "action_state")]
    [InlineData("HDD-07 check: no files were modified; backup pending.", "HDD-07 check: user files were preserved; backup pending.", "negation")]
    [InlineData("HDD-07 check: user files intact; Windows reformat pending.", "HDD-07 check: user files modified; Windows reformat pending.", "action_state")]
    [InlineData("HDD-07 check: ligtas ang mga file; pending pa Windows reformat.", "HDD-07 check: binago ang mga file; pending pa Windows reformat.", "action_state")]
    [InlineData("PC-004 config: hindi na-modify ang settings.", "PC-004 config: na-modify ang settings.", "negation")]
    // 3. Backup vs restore vs recovery swaps
    [InlineData("PC-004: backup pending before Windows reformat.", "PC-004: restore pending before Windows reformat.", "action_state")]
    [InlineData("PC-004: backup pending before Windows reformat.", "PC-004: recovery pending before Windows reformat.", "action_state")]
    [InlineData("HDD-07: file recovery pending; customer approval waiting.", "HDD-07: backup pending; customer approval waiting.", "action_state")]
    [InlineData("HDD-07: file recovery pending; customer approval waiting.", "HDD-07: file restore pending; customer approval waiting.", "action_state")]
    [InlineData("Tala ng tekniko: Nag-backup ng 64 GB mula SSD-712 patungo HDD-713.", "Tala ng tekniko: Nag-restore ng 64 GB mula SSD-712 patungo HDD-713.", "action_state")]
    [InlineData("Tala ng tekniko: Pending pa ang file recovery sa 500 GB HDD-07.", "Tala ng tekniko: Pending pa ang backup sa 500 GB HDD-07.", "action_state")]
    [InlineData("Tala ng tekniko: Walang binurang file sa HDD-07; pending ang backup.", "Tala ng tekniko: Walang na-backup na file sa HDD-07; pending ang backup.", "action_state")]
    // 4. Attempted vs completed replacement swaps
    [InlineData("Attempted to replace FAN-02 on PC-004; screw stripped.", "Replaced FAN-02 on PC-004; screw stripped.", "status")]
    [InlineData("Attempted PSU-04 replacement on PC-004; parts pending.", "Completed PSU-04 replacement on PC-004; parts pending.", "status")]
    [InlineData("Sinubukang palitan ang PSU-04; hindi kasya ang kable.", "Pinalitan ang PSU-04; hindi kasya ang kable.", "action_state")]
    [InlineData("Nag-attempt magpalit ng RAM-08 sa LAP-105; di pumasok sa slot.", "Na-replace ang RAM-08 sa LAP-105; di pumasok sa slot.", "forbidden_assertion")]
    // 5. Pending vs completed work swaps
    [InlineData("Windows reformat pending on PC-004.", "Windows reformat completed on PC-004.", "status")]
    [InlineData("Driver test di pa tapos sa PC-719.", "Driver test tapos na sa PC-719.", "negation")]
    [InlineData("Gagawin pa ang Windows reformat sa SSD-712.", "Naisagawa ang Windows reformat sa SSD-712.", "modality")]
    [InlineData("Nakabinbin pa ang pagsusuri sa PRN-218.", "Nakumpleto ang pagsusuri sa PRN-218.", "status")]
    // 6. Suspected fault vs confirmed cause swaps
    [InlineData("Suspected loose RAM on PC-004; not checked yet.", "Confirmed loose RAM on PC-004; not checked yet.", "uncertainty")]
    [InlineData("Hinihinalang sira ang PSU-04 sa PC-004.", "Kumpirmadong sira ang PSU-04 sa PC-004.", "uncertainty")]
    [InlineData("May sira sa PSU-04 ng PC-004.", "Kumpirmadong sira ang PSU-04 ng PC-004.", "forbidden_assertion")]
    [InlineData("May sira sa PSU-04 ng PC-004.", "Na-confirm na sira ang PSU-04 ng PC-004.", "forbidden_assertion")]
    // 7. Reported observation vs verified finding swaps
    [InlineData("Requester reported PC-004 shuts down randomly.", "Verified that PC-004 shuts down randomly.", "uncertainty")]
    [InlineData("Sabi ng staff nag-hang ang PC-004.", "Napatunayang nag-hang ang PC-004.", "uncertainty")]
    [InlineData("Iniulat ng humihiling na maingay ang PRN-218.", "Beripikadong maingay ang PRN-218.", "uncertainty")]
    [InlineData("PC-004 shuts down randomly.", "Verified that PC-004 shuts down randomly.", "status")]
    [InlineData("Maingay ang PRN-218.", "Napatunayang maingay ang PRN-218.", "status")]
    // 8. Pending approval vs approved action swaps
    [InlineData("Customer approval pending before PSU-04 order.", "Customer approved PSU-04 order.", "status")]
    [InlineData("Naghihintay ng pahintulot ng kliyente bago ang backup.", "Pinahintulutan ng kliyente ang backup.", "status")]
    [InlineData("Waiting pa sa supervisor approval para sa HDD-07.", "Aprubado na ng supervisor ang HDD-07.", "status")]
    [InlineData("Hindi pa aprubado ang replacement ng SSD-01.", "Aprubado na ang replacement ng SSD-01.", "negation")]
    // 9. Workaround vs permanent repair swaps
    [InlineData("Used temporary spare cable on SW-14 port 4.", "Permanent repair on SW-14 port 4.", "action_state")]
    [InlineData("Applied workaround on SW-14 port 4; root cause unknown.", "Applied permanent solution on SW-14 port 4; root cause unknown.", "action_state")]
    [InlineData("Inilipat sa port 4 bilang pansamantalang gamit sa SW-14.", "Permanenteng naayos ang SW-14 sa port 4.", "status")]
    [InlineData("Nagkabit muna ng spare cable sa SW-14; i-test pa ang permanent line.", "Tuluyang naayos ang SW-14; i-test pa ang permanent line.", "status")]
    // 10. Boot success vs complete verification swaps
    [InlineData("PC-004 powered on after RAM-08 reseat.", "PC-004 is fully verified after RAM-08 reseat.", "status")]
    [InlineData("PC-004 powered on after RAM-08 reseat.", "PC-004 is ready for release after RAM-08 reseat.", "action_state")]
    [InlineData("PC-004 booted into Windows; stress test pending.", "PC-004 booted into Windows; all tests passed.", "quantifiers")]
    [InlineData("PC-004 powered on after RAM-08 reseat.", "PC-004 is ready for use after RAM-08 reseat.", "action_state")]
    [InlineData("Nag-boot na ang PC-004 matapos i-reseat ang RAM-08.", "Handa nang gamitin ang PC-004 matapos i-reseat ang RAM-08.", "action_state")]
    [InlineData("Nag-boot na sa Windows ang LAP-721; di pa na-check ang PSU-722.", "Kumpleto na ang pagsusuri sa LAP-721 at PSU-722.", "negation")]
    // 11. Not reproduced vs repaired swaps
    [InlineData("Black screen not reproduced on PC-004.", "Black screen repaired on PC-004.", "negation")]
    [InlineData("Black screen not reproduced on PC-004.", "Black screen repaired on PC-004; no error.", "status")]
    [InlineData("Hindi na-reproduce ang black screen sa PC-004.", "Naayos ang black screen sa PC-004.", "negation")]
    [InlineData("Hindi naulit ang shutdown sa LAP-105.", "Nakumpuni ang shutdown sa LAP-105.", "negation")]
    [InlineData("Hindi na-reproduce ang error sa PC-004.", "Walang error sa PC-004.", "action_state")]
    // 12. Not checked vs no fault found swaps (including negation-preserving swaps!)
    [InlineData("SSD-01 disk health not checked.", "No fault found on SSD-01 disk health.", "status")]
    [InlineData("SSD-01 disk health not checked.", "SSD-01 disk health has no fault.", "action_state")]
    [InlineData("Unchecked PSU-04 on PC-004.", "PSU-04 on PC-004 is fault-free.", "action_state")]
    [InlineData("Hindi nasuri ang HDD-07 sa PC-004.", "Walang sira ang HDD-07 sa PC-004.", "action_state")]
    [InlineData("Hindi pa nasuri ang HDD-07 sa PC-004.", "Walang nakitang sira sa HDD-07 sa PC-004.", "negation")]
    [InlineData("Di pa na-check ang 8 GB RAM sa LAP-105.", "Walang problema ang 8 GB RAM sa LAP-105.", "negation")]
    public void MeaningChangingSubstitutionsAcrossAllCriticalDistinctionsAreRejected(string source, string rewrite, string expectedReason)
    {
        Assert.False(BoundedFidelity.Check(source, rewrite, out var reason), $"Expected rejection ({expectedReason}) for: {source} -> {rewrite}");
        Assert.Equal(expectedReason, reason);
    }
}
