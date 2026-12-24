namespace Vora.Application.Auth;

public sealed class ProfileTokenResult
{
    public string? Token { get; private init; }
    public bool ProfileExists { get; private init; }
    public bool PinRequired { get; private init; }
    public bool PinIncorrect { get; private init; }
    public bool IsServerAdmin { get; private init; }

    public bool Succeeded => Token != null;

    public static ProfileTokenResult Issued(string token, bool isServerAdmin) => new() { Token = token, ProfileExists = true, IsServerAdmin = isServerAdmin };

    public static ProfileTokenResult NotFound() => new();

    public static ProfileTokenResult PinRejected(bool missing) => new()
    {
        ProfileExists = true,
        PinRequired = missing,
        PinIncorrect = !missing
    };
}
