namespace Aurl;

public sealed class AurlException : Exception
{
    public AurlException(string code, string message) : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}
