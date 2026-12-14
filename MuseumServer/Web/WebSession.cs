namespace MuseumServer.Web;

public sealed class WebSession
{
    public string? Token { get; private set; }
    public string? UserType { get; private set; }
    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(Token);
    public bool IsAdmin => UserType == "admin";

    public event Action? Changed;

    public void SignIn(string token, string userType)
    {
        Token = token;
        UserType = userType;
        Changed?.Invoke();
    }

    public void SignOut()
    {
        Token = null;
        UserType = null;
        Changed?.Invoke();
    }
}
