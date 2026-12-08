namespace Goldtech.Api.Data;

public sealed class AcceptedDraftOrigin
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid ActorId { get; set; }
    public string Operation { get; set; } = "";
    public string SourceText { get; set; } = "";
    public string AcceptedText { get; set; } = "";
    public long AcceptedTicketVersion { get; set; }
    public DateTimeOffset At { get; set; }
}
public record DraftOriginInput(string SourceText, bool ReviewAccepted);
public record DraftOriginPage(List<AcceptedDraftOrigin> Items, Guid? NextCursor);
