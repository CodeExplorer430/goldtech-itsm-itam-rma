namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>
/// One Idempotency-Key per logical submission. Retrying the same operation, ticket version and payload (for example
/// after a network failure) reuses the key so the server replays instead of duplicating; any change gets a new key.
/// </summary>
public sealed class IdempotencyKeys
{
    private string? _signature;
    private string? _key;

    public string KeyFor(string operation, string etag, string payload)
    {
        var signature = $"{operation}\n{etag}\n{payload}";
        if (signature != _signature)
        {
            _signature = signature;
            _key = Guid.NewGuid().ToString("N");
        }

        return _key!;
    }

    public void Reset()
    {
        _signature = null;
        _key = null;
    }
}
