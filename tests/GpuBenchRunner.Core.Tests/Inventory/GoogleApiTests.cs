using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GpuBenchRunner.Core.Inventory;

namespace GpuBenchRunner.Core.Tests.Inventory;

/// <summary>The service account sign-in and the Sheets calls, against a fake HTTP server. Nothing reaches Google.</summary>
public sealed class GoogleApiTests : IDisposable
{
    private const string Email = "runner@bench-test.iam.gserviceaccount.com";
    private const string TokenUri = "https://oauth2.example.test/token";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly FakeHandler _handler = new();
    private readonly HttpClient _http;
    private DateTimeOffset _now = new(2026, 11, 15, 8, 0, 0, TimeSpan.Zero);

    public GoogleApiTests() => _http = new HttpClient(_handler);

    public void Dispose()
    {
        _http.Dispose();
        _rsa.Dispose();
    }

    /// <summary>A key file shaped like Google's, with a key made for this test.</summary>
    private string KeyJson() => JsonSerializer.Serialize(new Dictionary<string, string>
    {
        ["type"] = "service_account",
        ["project_id"] = "bench-test",
        ["private_key_id"] = "0123",
        ["private_key"] = _rsa.ExportPkcs8PrivateKeyPem() + "\n",
        ["client_email"] = Email,
        ["token_uri"] = TokenUri,
    });

    private GoogleServiceAccount Account() => GoogleServiceAccount.Parse(KeyJson(), _http, () => _now);

    private void AnswerToken(string token = "ya29.test", int expiresIn = 3599) =>
        _handler.Answer(r => r.RequestUri!.ToString() == TokenUri, HttpStatusCode.OK,
            $$"""{"access_token":"{{token}}","expires_in":{{expiresIn}},"token_type":"Bearer"}""");

    [Fact]
    public void The_assertion_is_a_JWT_signed_with_the_key()
    {
        using var account = Account();

        var parts = account.CreateAssertion().Split('.');

        Assert.Equal(3, parts.Length);
        Assert.True(_rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), FromBase64Url(parts[2]),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        using var header = JsonDocument.Parse(FromBase64Url(parts[0]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());
        using var claims = JsonDocument.Parse(FromBase64Url(parts[1]));
        var c = claims.RootElement;
        Assert.Equal(Email, c.GetProperty("iss").GetString());
        Assert.Equal("https://www.googleapis.com/auth/spreadsheets", c.GetProperty("scope").GetString());
        Assert.Equal(TokenUri, c.GetProperty("aud").GetString());
        Assert.Equal(_now.ToUnixTimeSeconds(), c.GetProperty("iat").GetInt64());
        Assert.Equal(_now.ToUnixTimeSeconds() + 3600, c.GetProperty("exp").GetInt64());
    }

    [Fact]
    public async Task The_token_is_fetched_once_and_reused_until_it_nearly_expires()
    {
        AnswerToken();
        using var account = Account();

        Assert.Equal("ya29.test", await account.GetAccessTokenAsync());
        _now = _now.AddMinutes(50);
        await account.GetAccessTokenAsync();
        Assert.Single(_handler.Requests);

        var form = _handler.Bodies[0];
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Ajwt-bearer", form);
        Assert.Contains("assertion=", form);

        _now = _now.AddMinutes(9); // 59 min: within two minutes of expiry
        await account.GetAccessTokenAsync();
        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task A_refused_sign_in_says_why()
    {
        _handler.Answer(_ => true, HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"Invalid JWT Signature."}""");
        using var account = Account();

        var ex = await Assert.ThrowsAsync<InventoryException>(() => account.GetAccessTokenAsync());

        Assert.Contains("invalid_grant (Invalid JWT Signature.)", ex.Message);
        Assert.False(ex.IsTransient);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"type":"authorized_user","client_email":"a@b","private_key":"x"}""")]
    [InlineData("not json")]
    public void A_file_that_is_not_a_service_account_key_is_rejected(string json)
    {
        Assert.Throws<InventoryException>(() => GoogleServiceAccount.Parse(json, _http));
    }

    [Fact]
    public void A_missing_key_file_names_its_path()
    {
        var path = Path.Combine(Path.GetTempPath(), "GpuBenchRunnerTests", Guid.NewGuid().ToString("N"), "google-service-account.json");

        var ex = Assert.Throws<InventoryException>(() => GoogleServiceAccount.Load(path, _http));

        Assert.Contains(path, ex.Message);
    }

    [Fact]
    public async Task Rows_are_read_unformatted_with_the_token()
    {
        AnswerToken();
        _handler.Answer(r => r.RequestUri!.Host == "sheets.googleapis.com", HttpStatusCode.OK,
            """{"range":"'MAIN LIST'!A1:Z3","majorDimension":"ROWS","values":[["","Title"],["Card ID","POST?","VRAM Size (Gb)"],["Zotac-750Ti-Mini",true,0.125],["X",false]]}""");
        using var account = Account();
        var api = new GoogleSheetsApi(_http, account, "sheet-123");

        var rows = await api.GetRowsAsync("'MAIN LIST'");

        Assert.Equal(["Zotac-750Ti-Mini", "TRUE", "0.125"], rows[2]);
        Assert.Equal(["X", "FALSE"], rows[3]);
        var request = _handler.Requests[1];
        Assert.Equal("Bearer ya29.test", request.Headers.Authorization!.ToString());
        Assert.Equal("https://sheets.googleapis.com/v4/spreadsheets/sheet-123/values/%27MAIN%20LIST%27?majorDimension=ROWS&valueRenderOption=UNFORMATTED_VALUE",
            request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Cells_are_written_raw_in_one_batch()
    {
        AnswerToken();
        _handler.Answer(r => r.RequestUri!.AbsolutePath.EndsWith("values:batchUpdate"), HttpStatusCode.OK, "{}");
        using var account = Account();
        var api = new GoogleSheetsApi(_http, account, "sheet-123");

        await api.UpdateCellsAsync([new CellUpdate("'MAIN LIST'!O3", true), new CellUpdate("'MAIN LIST'!E3", "Fully Functional")]);

        Assert.Equal(HttpMethod.Post, _handler.Requests[1].Method);
        using var body = JsonDocument.Parse(_handler.Bodies[1]);
        Assert.Equal("RAW", body.RootElement.GetProperty("valueInputOption").GetString());
        var data = body.RootElement.GetProperty("data");
        Assert.Equal("'MAIN LIST'!O3", data[0].GetProperty("range").GetString());
        Assert.True(data[0].GetProperty("values")[0][0].GetBoolean());
        Assert.Equal("Fully Functional", data[1].GetProperty("values")[0][0].GetString());
    }

    [Fact]
    public async Task A_sheet_not_shared_with_the_account_says_so()
    {
        AnswerToken();
        _handler.Answer(_ => true, HttpStatusCode.Forbidden, """{"error":{"code":403,"message":"The caller does not have permission","status":"PERMISSION_DENIED"}}""");
        using var account = Account();
        var api = new GoogleSheetsApi(_http, account, "sheet-123");

        var ex = await Assert.ThrowsAsync<InventoryException>(() => api.GetRowsAsync("'MAIN LIST'"));

        Assert.Contains("403: The caller does not have permission", ex.Message);
        Assert.Contains($"Share the sheet with {Email}", ex.Message);
        Assert.False(ex.IsTransient);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    public async Task Google_errors_worth_trying_again_are_transient(HttpStatusCode status, bool transient)
    {
        AnswerToken();
        _handler.Answer(_ => true, status, "{}");
        using var account = Account();

        var ex = await Assert.ThrowsAsync<InventoryException>(() => new GoogleSheetsApi(_http, account, "s").GetRowsAsync("'MAIN LIST'"));

        Assert.Equal(transient, ex.IsTransient);
    }

    [Fact]
    public async Task An_unreachable_network_is_transient()
    {
        AnswerToken();
        _handler.Fail(r => r.RequestUri!.Host == "sheets.googleapis.com", new HttpRequestException("No such host is known."));
        using var account = Account();

        var ex = await Assert.ThrowsAsync<InventoryException>(() => new GoogleSheetsApi(_http, account, "s").GetRowsAsync("'MAIN LIST'"));

        Assert.True(ex.IsTransient);
        Assert.Contains("No such host", ex.Message);
    }

    private static byte[] FromBase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>Answers requests from a list of rules, first match wins; records each request and its body.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly List<(Func<HttpRequestMessage, bool> Match, Func<HttpResponseMessage> Respond)> _rules = [];

        public List<HttpRequestMessage> Requests { get; } = [];

        public List<string> Bodies { get; } = [];

        public void Answer(Func<HttpRequestMessage, bool> match, HttpStatusCode status, string json) =>
            _rules.Add((match, () => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") }));

        public void Fail(Func<HttpRequestMessage, bool> match, Exception ex) =>
            _rules.Add((match, () => throw ex));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            foreach (var (match, respond) in _rules)
            {
                if (match(request))
                    return respond();
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("no rule") };
        }
    }
}
