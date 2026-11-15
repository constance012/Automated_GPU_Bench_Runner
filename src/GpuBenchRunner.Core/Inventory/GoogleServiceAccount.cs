using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GpuBenchRunner.Core.Inventory;

/// <summary>
/// Signs in to Google as a service account from its JSON key file: a JWT signed with the key is exchanged for an
/// access token (OAuth 2.0 JWT bearer grant), cached until shortly before it expires. No user sign-in, nothing expires.
/// </summary>
public sealed class GoogleServiceAccount : IDisposable
{
    public const string SheetsScope = "https://www.googleapis.com/auth/spreadsheets";

    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromMinutes(2);

    private readonly RSA _key;
    private readonly string _tokenUri;
    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _now;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _tokenExpires;

    private GoogleServiceAccount(string email, RSA key, string tokenUri, HttpClient http, Func<DateTimeOffset>? now)
    {
        Email = email;
        _key = key;
        _tokenUri = tokenUri;
        _http = http;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>The account's email: the sheet must be shared with it as an editor.</summary>
    public string Email { get; }

    /// <summary>Reads a key file downloaded from Google Cloud (Service accounts → Keys → Add key → JSON).</summary>
    public static GoogleServiceAccount Load(string keyPath, HttpClient http, Func<DateTimeOffset>? now = null)
    {
        if (!File.Exists(keyPath))
            throw new InventoryException($"The service account key file is missing: {keyPath}");

        try
        {
            return Parse(File.ReadAllText(keyPath), http, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InventoryException($"Could not read the service account key {keyPath}: {ex.Message}", ex);
        }
    }

    public static GoogleServiceAccount Parse(string json, HttpClient http, Func<DateTimeOffset>? now = null)
    {
        KeyFile? key;
        try
        {
            key = JsonSerializer.Deserialize<KeyFile>(json);
        }
        catch (JsonException ex)
        {
            throw new InventoryException($"The service account key is not valid JSON: {ex.Message}", ex);
        }

        if (key is null || key.Type != "service_account" || string.IsNullOrWhiteSpace(key.ClientEmail) || string.IsNullOrWhiteSpace(key.PrivateKey))
            throw new InventoryException("The key file is not a Google service account key (type \"service_account\" with client_email and private_key).");

        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(key.PrivateKey);
        }
        catch (ArgumentException ex)
        {
            rsa.Dispose();
            throw new InventoryException($"The service account key's private_key could not be read: {ex.Message}", ex);
        }

        var tokenUri = string.IsNullOrWhiteSpace(key.TokenUri) ? "https://oauth2.googleapis.com/token" : key.TokenUri;
        return new GoogleServiceAccount(key.ClientEmail, rsa, tokenUri, http, now);
    }

    /// <summary>An access token for the Sheets API, reused until two minutes before it expires.</summary>
    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_token is not null && _now() < _tokenExpires - ExpiryMargin)
                return _token;

            using var request = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = CreateAssertion(),
            });
            using var response = await _http.PostAsync(_tokenUri, request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new InventoryException($"Google refused the service account sign-in ({(int)response.StatusCode}): {GoogleSheetsApi.ErrorText(body)}")
                {
                    IsTransient = GoogleSheetsApi.IsTransient(response.StatusCode),
                };
            }

            var token = JsonSerializer.Deserialize<TokenResponse>(body);
            if (string.IsNullOrEmpty(token?.AccessToken))
                throw new InventoryException("Google's sign-in answer had no access token.");

            _token = token.AccessToken;
            _tokenExpires = _now() + TimeSpan.FromSeconds(token.ExpiresIn > 0 ? token.ExpiresIn : 3600);
            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>The signed JWT: issuer = the account, scope = Sheets, audience = the token endpoint, valid one hour.</summary>
    internal string CreateAssertion()
    {
        var issued = _now().ToUnixTimeSeconds();
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var claims = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iss = Email,
            scope = SheetsScope,
            aud = _tokenUri,
            iat = issued,
            exp = issued + 3600,
        }));
        var signed = $"{header}.{claims}";
        var signature = _key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{signed}.{Base64Url(signature)}";
    }

    internal static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        _key.Dispose();
        _lock.Dispose();
    }

    private sealed class KeyFile
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("client_email")]
        public string? ClientEmail { get; set; }

        [JsonPropertyName("private_key")]
        public string? PrivateKey { get; set; }

        [JsonPropertyName("token_uri")]
        public string? TokenUri { get; set; }
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}
