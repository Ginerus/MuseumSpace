namespace MuseumClient.Models
{
    public enum AuthResult
    {
        Success,
        InvalidCredentials,
        InvalidRequest,
        ServerUnavailable,
        ServerError,
        TooManyAttempts
    }
}