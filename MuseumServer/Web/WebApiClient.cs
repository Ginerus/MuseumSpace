using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace MuseumServer.Web;

public sealed class WebApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly WebSession _session;

    public WebApiClient(
        HttpClient http,
        Microsoft.AspNetCore.Components.NavigationManager navigation,
        WebSession session,
        IServer server,
        IConfiguration configuration)
    {
        _http = http;
        _http.BaseAddress = ResolveApiBaseUri(navigation, server, configuration);
        _http.Timeout = TimeSpan.FromMinutes(15);
        _session = session;
    }

    private static Uri ResolveApiBaseUri(
        Microsoft.AspNetCore.Components.NavigationManager navigation,
        IServer server,
        IConfiguration configuration)
    {
        var configuredAddress = configuration["WebClient:ApiBaseUrl"];
        if (Uri.TryCreate(configuredAddress, UriKind.Absolute, out var configuredUri))
            return EnsureTrailingSlash(configuredUri);

        var browserUri = new Uri(navigation.BaseUri);
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;
        var parsedAddresses = addresses?
            .Select(address => Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri : null)
            .Where(uri => uri != null)
            .ToList();

        // Предпочитаем локальный HTTP endpoint, чтобы сервер не ходил через публичный домен/прокси.
        // HTTPS используем напрямую только если Kestrel уже слушает loopback: так не ломаем TLS-сертификаты публичного домена.
        var localAddress = parsedAddresses?.FirstOrDefault(uri =>
                uri!.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
            ?? parsedAddresses?.FirstOrDefault(uri => uri!.IsLoopback);

        if (localAddress == null)
            return EnsureTrailingSlash(browserUri);

        var builder = new UriBuilder(localAddress);
        if (builder.Path == "/" && browserUri.AbsolutePath != "/")
            builder.Path = browserUri.AbsolutePath;
        if (builder.Host is "0.0.0.0" or "::" or "[::]" or "*" or "+")
            builder.Host = builder.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
                ? "localhost"
                : "127.0.0.1";

        return EnsureTrailingSlash(builder.Uri);
    }

    private static Uri EnsureTrailingSlash(Uri uri)
    {
        var builder = new UriBuilder(uri);
        if (!builder.Path.EndsWith("/", StringComparison.Ordinal))
            builder.Path += "/";
        return builder.Uri;
    }

    public async Task<JsonDocument> GetJsonAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Get, endpoint);
        using var response = await _http.SendAsync(request, cancellationToken);
        return await ReadJsonResponseAsync(response, cancellationToken);
    }

    public async Task<JsonDocument> SendJsonAsync(HttpMethod method, string endpoint, object? payload = null, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(method, endpoint);
        if (payload != null)
            request.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

        using var response = await _http.SendAsync(request, cancellationToken);
        return await ReadJsonResponseAsync(response, cancellationToken);
    }

    public async Task<byte[]> SendForBytesAsync(HttpMethod method, string endpoint, object? payload = null, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(method, endpoint);
        if (payload != null)
            request.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public async Task<(bool Success, string Message)> LoginAsync(string userType, string password, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/Session/register")
        {
            Content = JsonContent.Create(new { userType, password }, options: JsonOptions)
        };
        if (!string.IsNullOrWhiteSpace(_session.ClientIpAddress))
            request.Headers.TryAddWithoutValidation("X-MuseumSpace-WebClient-IP", _session.ClientIpAddress);
        request.Headers.TryAddWithoutValidation("X-MuseumSpace-WebClient-Key", _session.ClientRateLimitKey);

        using var response = await _http.SendAsync(request, cancellationToken);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var message = json.RootElement.TryGetProperty("message", out var error) ? error.GetString() : "Не удалось выполнить вход.";
            return (false, message ?? "Не удалось выполнить вход.");
        }

        var root = json.RootElement;
        var token = root.TryGetProperty("token", out var tokenElement) ? tokenElement.GetString() : null;
        var role = root.TryGetProperty("userType", out var roleElement) ? roleElement.GetString() : userType;
        if (string.IsNullOrWhiteSpace(token))
            return (false, "Сервер не вернул токен сессии.");

        _session.SignIn(token, role ?? userType);
        return (true, string.Empty);
    }

    public async Task<JsonDocument> SendFormAsync(HttpMethod method, string endpoint, IReadOnlyDictionary<string, string> fields, Microsoft.AspNetCore.Components.Forms.IBrowserFile? file = null, string? fileField = null, CancellationToken cancellationToken = default)
    {
        using var content = new MultipartFormDataContent();
        foreach (var field in fields)
            content.Add(new StringContent(field.Value), field.Key);

        if (file != null && !string.IsNullOrWhiteSpace(fileField))
        {
            var stream = file.OpenReadStream(500L * 1024 * 1024, cancellationToken);
            var fileContent = new StreamContent(stream);
            content.Add(fileContent, fileField, Path.GetFileName(file.Name));
        }

        using var request = CreateRequest(method, endpoint);
        request.Content = content;
        using var response = await _http.SendAsync(request, cancellationToken);
        return await ReadJsonResponseAsync(response, cancellationToken);
    }

    public async Task<byte[]> GetFileAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        using var request = CreateRequest(HttpMethod.Get, endpoint);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string endpoint)
    {
        var normalizedEndpoint = endpoint.TrimStart('/');
        if (!normalizedEndpoint.StartsWith("api/", StringComparison.OrdinalIgnoreCase))
            normalizedEndpoint = "api/" + normalizedEndpoint;

        var request = new HttpRequestMessage(method, normalizedEndpoint);
        if (_session.IsAuthenticated)
            request.Headers.TryAddWithoutValidation("token", _session.Token);
        return request;
    }

    private async Task<JsonDocument> ReadJsonResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
            throw await CreateApiExceptionAsync(response, cancellationToken);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
    }

    private async Task<Exception> CreateApiExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && _session.IsAuthenticated)
            _session.SignOut();

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var message = body;
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.TryGetProperty("message", out var value))
                message = value.GetString() ?? body;
        }
        catch (JsonException) { }

        return new HttpRequestException($"Ошибка сервера ({(int)response.StatusCode}): {message}", null, response.StatusCode);
    }
}
