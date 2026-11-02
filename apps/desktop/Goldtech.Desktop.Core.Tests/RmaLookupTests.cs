using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

// Read-only lookup of registered customer product service cases (SPEC-004 FR-001). Synthetic demo fixtures.
[Trait("Kind", "Mock")]
public class RmaLookupTests
{
    private readonly DemoRmaAssessmentApi _demo = new();

    [Fact]
    public async Task Search_by_serial_finds_the_case_and_selecting_it_opens_the_assessment()
    {
        var vm = new RmaWorkbenchViewModel(_demo, isDemo: true) { Query = "syn-mon" };

        await vm.SearchCommand.ExecuteAsync(null);
        var hit = Assert.Single(vm.Results);
        Assert.Equal("RMA-DEMO-0002", hit.Reference);

        await vm.OpenCaseCommand.ExecuteAsync(hit);

        Assert.Equal(DemoRmaAssessmentApi.CompletedCaseId, vm.Assessment.Current!.CaseId);
    }

    [Fact]
    public async Task Search_by_reference_and_no_match_message()
    {
        var vm = new RmaWorkbenchViewModel(_demo, isDemo: true) { Query = "RMA-DEMO-0001" };
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Single(vm.Results);

        vm.Query = "NOPE-404";
        await vm.SearchCommand.ExecuteAsync(null);

        Assert.Empty(vm.Results);
        Assert.Contains("No registered service case", vm.SearchMessage);
    }

    [Fact]
    public void Blank_query_cannot_be_searched()
    {
        var vm = new RmaWorkbenchViewModel(_demo, isDemo: false) { Query = "   " };

        Assert.False(vm.SearchCommand.CanExecute(null));
        Assert.Equal(string.Empty, vm.Notice);
    }

    [Fact]
    public async Task Search_failure_shows_a_safe_message_and_clears_stale_results()
    {
        var session = TestSupport.SignedInTechnician();
        var vm = new RmaWorkbenchViewModel(_demo, isDemo: true, session) { Query = "SYN" };
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Results.Count);

        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized, "corr-rma-2");
        await vm.SearchCommand.ExecuteAsync(null);

        Assert.Empty(vm.Results);
        Assert.Contains("ref corr-rma-2", vm.SearchMessage);
        Assert.True(session.IsExpired);
    }
}
