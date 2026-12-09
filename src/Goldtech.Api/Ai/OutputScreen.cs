namespace Goldtech.Api.Ai;

// A suggestion must not bring in credential-like or instruction-like text that the source did not already contain, under any edit policy.
public static class OutputScreen
{
    public static bool Introduces(string source, string suggestion) =>
        (Fidelity.HasCredentials(suggestion) && !Fidelity.HasCredentials(source)) || (Fidelity.Suspicious(suggestion) && !Fidelity.Suspicious(source));
}
