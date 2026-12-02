// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;

namespace WindowHub;

// Stage 3.2: local personal Sign in with ChatGPT; no API key and no webview.
// Secrets are encrypted with Windows DPAPI for the signed-in Windows user.
internal sealed class ChatGptSignIn
{
    private const string Issuer = "https://auth.openai.com";
    private const string AuthorizeUrl = Issuer + "/api/accounts/authorize";
    private const string TokenUrl = Issuer + "/api/accounts/oauth/token";
    private const string JwksUrl = Issuer + "/.well-known/jwks.json";
    private const string Resource = "https://api.openai.com/v1";
    private const string RequestedScope =
        "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    private readonly string _directory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowHubExplore");
    private static readonly byte[] CredentialEntropy = Encoding.UTF8.GetBytes("WindowHubExplore.Account.v1");
    private AccountRecord? _account;
    private readonly SemaphoreSlim _renewalLock = new(1, 1);

    private bool TokenIsFresh => _account is not null &&
        _account.SavedAtUtc.AddSeconds(_account.ExpiresIn) > DateTimeOffset.UtcNow.AddMinutes(2);

    public string ConnectionStatus => _account is null
        ? "ChatGPT bağlı değil"
        : !TokenIsFresh
            ? "Oturumun süresi doldu · yeniden bağlan"
            : (_account.Scopes ?? Array.Empty<string>()).Contains("chatgpt.tokens.use.direct", StringComparer.Ordinal)
                ? "ChatGPT bağlı · AI mesajı göndermeye hazır"
                : "Hesap bağlı · Plus kullanım izni verilmedi";
    public bool HasAccount => _account is not null;
    internal bool HasPlanPermission => _account is not null &&
        (_account.Scopes ?? Array.Empty<string>()).Contains("chatgpt.tokens.use.direct", StringComparer.Ordinal);
    internal string? PlanNoticeKey => HasPlanPermission && _account is not null
        ? LocalExploreState.PlanNoticeKey(_account.Subject) : null;

    public ChatGptSignIn()
    {
        // Fail closed if Windows user-specific credential encryption cannot be read.
        try
        {
            var path = Path.Combine(_directory, "chatgpt-account.dat");
            if (File.Exists(path))
            {
                var encrypted = File.ReadAllBytes(path);
                var bytes = ProtectedData.Unprotect(encrypted, CredentialEntropy, DataProtectionScope.CurrentUser);
                _account = JsonSerializer.Deserialize<AccountRecord>(bytes);
                if (_account is null || string.IsNullOrWhiteSpace(_account.Subject) ||
                    string.IsNullOrWhiteSpace(_account.ClientId))
                    _account = null;
            }
        }
        catch
        {
            _account = null; // No token values or private error details in startup logs.
        }
    }

    public async Task<bool> SignOutAsync()
    {
        // Revoke remotely first where possible, then always remove protected local tokens.
        bool revocationConfirmed = _account is null;
        if (_account is { RefreshToken.Length: > 0 } selected)
        {
            try
            {
                using var discovery = await Http.GetAsync(Issuer + "/.well-known/openid-configuration");
                if (discovery.IsSuccessStatusCode)
                {
                    using var config = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync());
                    var endpoint = GetString(config.RootElement, "revocation_endpoint");
                    if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) &&
                        uri.Scheme == Uri.UriSchemeHttps && uri.Host == "auth.openai.com")
                    {
                        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                        {
                            ["token"] = selected.RefreshToken,
                            ["token_type_hint"] = "refresh_token",
                            ["client_id"] = selected.ClientId
                        });
                        using var result = await Http.PostAsync(uri, form);
                        revocationConfirmed = result.IsSuccessStatusCode;
                    }
                }
            }
            catch (Exception)
            {
                // Network failures must not prevent local sign-out.
            }
        }
        _account = null;
        var path = Path.Combine(_directory, "chatgpt-account.dat");
        if (File.Exists(path))
            File.Delete(path);
        return revocationConfirmed;
    }

    internal async Task<string> GetInferenceTokenAsync(CancellationToken ct = default)
    {
        if (_account is null)
            throw new SignInException("Önce ChatGPT hesabınızı bağlayın.");
        if (!(_account.Scopes ?? Array.Empty<string>()).Contains("chatgpt.tokens.use.direct", StringComparer.Ordinal))
            throw new SignInException("ChatGPT plan kullanım izni bulunamadı.");
        if (!await RefreshIfNeededAsync(ct) || _account is null)
            throw new SignInException("Oturum yenilenemedi, yeniden giriş yapın.");
        return _account.AccessToken;
    }

    public async Task<bool> RefreshIfNeededAsync(CancellationToken ct = default)
    {
        if (_account is null) return false;
        if (TokenIsFresh) return true;
        await _renewalLock.WaitAsync(ct);
        try
        {
            if (_account is null) return false;
            if (TokenIsFresh) return true;
            var prior = _account;
            if (string.IsNullOrWhiteSpace(prior.RefreshToken)) return false;
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["client_id"] = prior.ClientId,
                ["refresh_token"] = prior.RefreshToken,
                ["resource"] = Resource
            });
            using var response = await Http.PostAsync(TokenUrl, form, ct);
            if (!response.IsSuccessStatusCode)
                return false; // leave registration intact for a later user-initiated sign-in
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var body = json.RootElement;
            var newId = GetString(body, "id_token");
            if (!string.IsNullOrWhiteSpace(newId))
            {
                var verified = await ValidateIdentityAsync(newId, prior.ClientId, nonce: null, ct);
                if (!string.Equals(verified.Subject, prior.Subject, StringComparison.Ordinal))
                    return false;
            }
            var newScopes = GetString(body, "scope");
            var renewed = new AccountRecord
            {
                ClientId = prior.ClientId,
                HostId = prior.HostId,
                Subject = prior.Subject,
                Email = prior.Email,
                IdToken = string.IsNullOrWhiteSpace(newId) ? prior.IdToken : newId,
                AccessToken = RequiredString(body, "access_token"),
                RefreshToken = RequiredString(body, "refresh_token"),
                Scopes = string.IsNullOrWhiteSpace(newScopes)
                    ? prior.Scopes
                    : newScopes.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                ExpiresIn = GetPositiveInt(body, "expires_in", 3600),
                SavedAtUtc = DateTimeOffset.UtcNow
            };
            SaveAccount(renewed); // latest rotating refresh token saved atomically
            _account = renewed;
            return true;
        }
        finally
        {
            _renewalLock.Release();
        }
    }

    public async Task<string> SignInAsync(CancellationToken cancellationToken = default)
    {
        // Never persist an attempted account until its ID token signature/claims validate.
        var hostId = GetOrCreateHostId();
        var initial = _account is null;
        var selectedClientId = initial ? "dynamic_agent_client" : _account!.ClientId;
        var state = SecureRandom();
        var nonce = SecureRandom();
        var verifier = SecureRandom();
        var challenge = ToBase64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(4); // bind listener before launching the system browser
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var redirectUri = $"http://127.0.0.1:{port}/auth/callback";

        var parameters = new Dictionary<string, string>
        {
            ["client_id"] = selectedClientId,
            ["ext_agent_host_id"] = hostId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirectUri,
            ["scope"] = RequestedScope,
            ["resource"] = Resource,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = challenge
        };
        if (initial)
            parameters["agent_name_hint"] = "WindowHub Explore";
        else if (!string.IsNullOrEmpty(_account?.IdToken))
            parameters["id_token_hint"] = _account.IdToken!;

        var url = AuthorizeUrl + "?" + FormQuery(parameters);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        var callback = await WaitForCallbackAsync(listener, state, port, timeout.Token);
        if (!string.IsNullOrEmpty(callback.Error))
            throw new SignInException(callback.Error == "access_denied"
                ? "Giriş izni verilmedi veya işlem iptal edildi."
                : "ChatGPT giriş işlemi tamamlanamadı.");
        if (string.IsNullOrWhiteSpace(callback.Code))
            throw new SignInException("ChatGPT doğrulama kodu alınamadı.");

        var issuedClientId = initial ? callback.ClientId : selectedClientId;
        if (string.IsNullOrWhiteSpace(issuedClientId) || issuedClientId == "dynamic_agent_client" ||
            (!initial && callback.ClientId is not null &&
             !string.Equals(callback.ClientId, selectedClientId, StringComparison.Ordinal)))
            throw new SignInException("OpenAI uygulama kaydı doğrulanamadı.");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = issuedClientId,
            ["code"] = callback.Code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = redirectUri,
            ["resource"] = Resource
        });
        using var response = await Http.PostAsync(TokenUrl, form, timeout.Token);
        if (!response.IsSuccessStatusCode)
            throw new SignInException($"ChatGPT oturum yanıtı başarısız (HTTP {(int)response.StatusCode}).");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        var payload = json.RootElement;
        var idToken = RequiredString(payload, "id_token");
        var accessToken = RequiredString(payload, "access_token");
        var refreshToken = RequiredString(payload, "refresh_token");

        // Validate signature against OpenAI JWKS, exact issuer/client, expiration and nonce.
        var identity = await ValidateIdentityAsync(idToken, issuedClientId, nonce, timeout.Token);
        if (!initial && !string.Equals(_account!.Subject, identity.Subject, StringComparison.Ordinal))
            throw new SignInException("Bağlanılan ChatGPT hesabı önceki hesapla eşleşmedi.");

        var grantedScopes = GetString(payload, "scope")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var expiresIn = GetPositiveInt(payload, "expires_in", 3600);
        var record = new AccountRecord
        {
            ClientId = issuedClientId,
            HostId = hostId,
            Subject = identity.Subject,
            Email = identity.Email,
            IdToken = idToken,
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            Scopes = grantedScopes,
            ExpiresIn = expiresIn,
            SavedAtUtc = DateTimeOffset.UtcNow
        };

        SaveAccount(record); // commit new credentials only after all validation succeeds
        _account = record;
        return ConnectionStatus;
    }

    private async Task<(string Subject, string? Email)> ValidateIdentityAsync(
        string idToken, string clientId, string? nonce, CancellationToken ct)
    {
        using var jwksResponse = await Http.GetAsync(JwksUrl, ct);
        if (!jwksResponse.IsSuccessStatusCode)
            throw new SignInException("OpenAI kimlik doğrulama anahtarlarına erişilemiyor.");
        var json = await jwksResponse.Content.ReadAsStringAsync(ct);
        var keys = new JsonWebKeySet(json).GetSigningKeys();
        var validation = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = Issuer,
            ValidateAudience = true,
            ValidAudience = clientId,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = keys,
            RequireSignedTokens = true,
            ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256 },
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        try
        {
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            var principal = handler.ValidateToken(idToken, validation, out _);
            var claimedNonce = principal.FindFirst("nonce")?.Value;
            var subject = principal.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject) ||
                (nonce is not null &&
                 (claimedNonce is null || !ConstantTimeEquals(claimedNonce, nonce))))
                throw new SignInException("ChatGPT kimlik güvenlik kontrolü başarısız.");
            return (subject, principal.FindFirst("email")?.Value);
        }
        catch (SecurityTokenException)
        {
            throw new SignInException("ChatGPT kimlik imzası veya geçerlilik süresi doğrulanamadı.");
        }
    }

    private string GetOrCreateHostId()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "host-id.txt");
        if (File.Exists(path))
        {
            var existing = File.ReadAllText(path).Trim();
            if (existing.StartsWith("urn:uuid:", StringComparison.Ordinal) &&
                Guid.TryParse(existing["urn:uuid:".Length..], out _))
                return existing;
            throw new SignInException("WindowHub Explore cihaz kimliği geçersiz; kayıt korunarak inceleme gerekiyor.");
        }
        var value = "urn:uuid:" + Guid.NewGuid().ToString("D");
        File.WriteAllText(path, value);
        return value;
    }

    private void SaveAccount(AccountRecord record)
    {
        Directory.CreateDirectory(_directory);
        var destination = Path.Combine(_directory, "chatgpt-account.dat");
        var temp = destination + ".tmp";
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(record);
        try
        {
            var encrypted = ProtectedData.Protect(plaintext, CredentialEntropy, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(temp, encrypted);
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static async Task<Callback> WaitForCallbackAsync(
        TcpListener listener, string expectedState, int port, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            using var stream = client.GetStream();
            using var readLimit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readLimit.CancelAfter(TimeSpan.FromSeconds(10));
            var buffer = new byte[16384];
            var used = 0;
            while (used < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(used), readLimit.Token);
                if (read == 0) break;
                used += read;
                if (Encoding.ASCII.GetString(buffer, 0, used).Contains("\r\n\r\n", StringComparison.Ordinal))
                    break;
            }
            var text = Encoding.ASCII.GetString(buffer, 0, used);
            var line = text.Split("\r\n", 2, StringSplitOptions.None)[0];
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts[0] != "GET" ||
                !Uri.TryCreate($"http://127.0.0.1:{port}{parts[1]}", UriKind.Absolute, out var uri) ||
                uri.AbsolutePath != "/auth/callback")
            {
                await RespondAsync(stream, false, ct);
                continue;
            }
            var query = ParseQuery(uri.Query);
            query.TryGetValue("state", out var state);
            if (state is null || !ConstantTimeEquals(state, expectedState))
            {
                await RespondAsync(stream, false, ct);
                continue;
            }
            await RespondAsync(stream, true, ct);
            query.TryGetValue("code", out var code);
            query.TryGetValue("error", out var error);
            query.TryGetValue("client_id", out var clientId);
            return new Callback(code, error, clientId);
        }
    }

    private static async Task RespondAsync(NetworkStream stream, bool success, CancellationToken ct)
    {
        string okHtml = "<!doctype html><html lang=\"" + UiLanguage.Current + "\"><meta charset=\"utf-8\"><title>WindowHub Explore</title><body><h2>" + UiLanguage.T("WindowHub Explore bağlantısı işleniyor.") + "</h2><p>" + UiLanguage.T("Uygulamaya geri dönebilirsiniz.") + "</p></body></html>";
        string badHtml = "<!doctype html><html lang=\"" + UiLanguage.Current + "\"><meta charset=\"utf-8\"><title>WindowHub Explore</title><body><p>" + UiLanguage.T("Bu istek WindowHub Explore girişiyle eşleşmiyor.") + "</p></body></html>";
        var html = Encoding.UTF8.GetBytes(success ? okHtml : badHtml);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {(success ? "200 OK" : "404 Not Found")}\r\n" +
            "Content-Type: text/html; charset=utf-8\r\n" +
            "Cache-Control: no-store\r\n" +
            "Content-Security-Policy: default-src 'none'\r\n" +
            "Connection: close\r\n" +
            $"Content-Length: {html.Length}\r\n\r\n");
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(html, ct);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var segment in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = segment.Split('=', 2);
            string key = Uri.UnescapeDataString(parts[0].Replace('+', ' '));
            string value = parts.Length == 2 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "";
            if (!result.TryAdd(key, value))
                throw new SignInException("Tekrarlanan giriş parametresi reddedildi.");
        }
        return result;
    }

    private static string SecureRandom() => ToBase64Url(RandomNumberGenerator.GetBytes(32));
    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static bool ConstantTimeEquals(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));
    private static string FormQuery(Dictionary<string, string> parameters) =>
        string.Join("&", parameters.Select(x =>
            Uri.EscapeDataString(x.Key) + "=" + Uri.EscapeDataString(x.Value)));
    private static string GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";
    private static string RequiredString(JsonElement obj, string name) =>
        !string.IsNullOrWhiteSpace(GetString(obj, name)) ? GetString(obj, name)
            : throw new SignInException("OpenAI oturum yanıtında zorunlu alan eksik.");
    private static int GetPositiveInt(JsonElement obj, string name, int fallback) =>
        obj.TryGetProperty(name, out var number) && number.TryGetInt32(out var n) && n > 0 ? n : fallback;

    private sealed record Callback(string? Code, string? Error, string? ClientId);
    private sealed class AccountRecord
    {
        public string ClientId { get; set; } = "";
        public string HostId { get; set; } = "";
        public string Subject { get; set; } = "";
        public string? Email { get; set; }
        public string IdToken { get; set; } = "";
        public string AccessToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public string[] Scopes { get; set; } = Array.Empty<string>();
        public int ExpiresIn { get; set; }
        public DateTimeOffset SavedAtUtc { get; set; }
    }
}

internal sealed class SignInException(string message) : Exception(message);
