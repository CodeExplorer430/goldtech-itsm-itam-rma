using Goldtech.Api.Ai;
using Xunit;

namespace Goldtech.Api.Tests;

// Independent security review of bounded-v7 found active-voice, enclitic and "attempt" gaps. Each rewrite below changed a
// critical state while passing the earlier checker; each must now fail closed. The faithful paraphrases must still pass.
public sealed class AiBoundedV7FollowupTests
{
    [Theory]
    [InlineData("Technician note: Did not check SSD-01 disk health; PC-004 powered on.", "Technician note: No fault on SSD-01 disk health; PC-004 powered on.")]
    [InlineData("Di nag-check ng HDD-07; nag-boot na sa Windows ang PC-004.", "Walang error ang HDD-07; nag-boot na sa Windows ang PC-004.")]
    [InlineData("Black screen has not been reproduced on PC-004 during 30 minutes check.", "No black screen on PC-004 during 30 minutes check.")]
    [InlineData("Will attempt to replace FAN-02 on PC-004; screw stripped.", "Will replace FAN-02 on PC-004; screw stripped.")]
    public void ReviewedBypassesAreRejected(string source, string rewrite)
    {
        Assert.False(BoundedFidelity.Check(source, rewrite, out var reason), $"Expected rejection for: {source} -> {rewrite}");
        Assert.NotNull(reason);
    }

    [Theory]
    [InlineData("Technician note: Did not check SSD-01 disk health; PC-004 powered on.", "Technician note: SSD-01 disk health was not checked; PC-004 powered on.")]
    [InlineData("Black screen was not reproduced on PC-004 during 30 minutes check.", "Black screen has not been reproduced on PC-004 during 30 minutes check.")]
    [InlineData("Tala ng tekniko: Hindi na-reproduce ang black screen sa PC-004.", "Tala ng tekniko: Hindi ito na-reproduce ang black screen sa PC-004.")]
    [InlineData("Will attempt to replace FAN-02 on PC-004; screw stripped.", "Will attempt to replace FAN-02 on PC-004; the screw is stripped.")]
    public void FaithfulParaphrasesStillPass(string source, string rewrite)
    {
        Assert.True(BoundedFidelity.Check(source, rewrite, out var reason), reason);
    }
}
