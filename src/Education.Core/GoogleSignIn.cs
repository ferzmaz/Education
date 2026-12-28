using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Education.Core;

// The names Google gave this program. Not a password: Google itself says that a desktop program cannot keep them secret.
public sealed record GoogleClient(string Id, string Secret)
{
    // The file as it is downloaded from Google.
    public static GoogleClient? Read(string file)
    {
        if (!File.Exists(file)) return null; using var json = JsonDocument.Parse(File.ReadAllText(file)); var a = json.RootElement.GetProperty("installed"); return new(a.GetProperty("client_id").GetString()!, a.GetProperty("client_secret").GetString()!);
    }
}

// Signing in on the computer: Google's page opens in the learner's own browser and answers to a door on this computer only.
// The program never sees the password. It may use nothing but its own hidden folder.
public sealed class GoogleSignIn(HttpClient http, GoogleClient client, string accounts = "https://accounts.google.com", string tokens = "https://oauth2.googleapis.com")
{
    public const string Scope = "https://www.googleapis.com/auth/drive.appdata";
    private string pass = "", passFor = ""; private long until; private readonly SemaphoreSlim busy = new(1);
    private static string Short(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // Returns the lasting permission, to be kept encrypted.
    public async Task<string> SignIn(Action<string> open, string done, CancellationToken stop)
    {
        using var door = new TcpListener(IPAddress.Loopback, 0); door.Start(); string back = $"http://127.0.0.1:{((IPEndPoint)door.LocalEndpoint).Port}/", verifier = Short(RandomNumberGenerator.GetBytes(48)), state = Short(RandomNumberGenerator.GetBytes(24));
        open($"{accounts}/o/oauth2/v2/auth?client_id={Uri.EscapeDataString(client.Id)}&redirect_uri={Uri.EscapeDataString(back)}&response_type=code&scope={Uri.EscapeDataString(Scope)}&code_challenge={Short(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))}&code_challenge_method=S256&state={state}&access_type=offline&prompt=consent%20select_account");
        string code = await Answer(door, state, done, stop); using var json = await Ask(new() { ["client_id"] = client.Id, ["client_secret"] = client.Secret, ["code"] = code, ["code_verifier"] = verifier, ["grant_type"] = "authorization_code", ["redirect_uri"] = back }, stop); var a = json.RootElement;
        if (!a.TryGetProperty("scope", out var given) || !given.GetString()!.Split(' ').Contains(Scope)) throw new CloudException("NoFolder"); // The learner left the box unticked.
        string keep = a.TryGetProperty("refresh_token", out var lasting) ? lasting.GetString() ?? "" : ""; if (keep.Length == 0) throw new CloudException("Refused"); Remember(keep, a); return keep;
    }
    private static async Task<string> Answer(TcpListener door, string state, string done, CancellationToken stop)
    {
        while (true)
        {
            using var guest = await door.AcceptTcpClientAsync(stop);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(5000); var s = guest.GetStream(); using var read = new StreamReader(s, Encoding.ASCII, false, 1024, true); string line = await read.ReadLineAsync(limit.Token) ?? ""; while (await read.ReadLineAsync(limit.Token) is { Length: > 0 }) { }
                var parts = line.Split(' '); var q = parts.Length > 1 && parts[1].Contains('?') ? parts[1][(parts[1].IndexOf('?') + 1)..].Split('&').Select(x => x.Split('=', 2)).Where(x => x.Length == 2).GroupBy(x => x[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1])) : [];
                bool ours = q.GetValueOrDefault("state") == state; string page = ours ? $"<!doctype html><meta charset=utf-8><title>Education</title><body style=\"background:#141414;color:#fff;font:20px sans-serif;display:grid;place-items:center;height:90vh\"><p>{WebUtility.HtmlEncode(done)}</p>" : "";
                var body = Encoding.UTF8.GetBytes(page); await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), limit.Token); await s.WriteAsync(body, limit.Token); await s.FlushAsync(limit.Token);
                if (!ours) continue; if (q.TryGetValue("code", out var code)) return code; throw new CloudException("Cancelled");
            }
            catch (Exception ex) when (ex is IOException or SocketException || ex is OperationCanceledException && !stop.IsCancellationRequested) { }
        }
    }
    public async Task<string> Token(string keep, CancellationToken stop, bool fresh = false)
    {
        await busy.WaitAsync(stop);
        try
        {
            if (!fresh && passFor == keep && Environment.TickCount64 < until) return pass; using var json = await Ask(new() { ["client_id"] = client.Id, ["client_secret"] = client.Secret, ["refresh_token"] = keep, ["grant_type"] = "refresh_token" }, stop); Remember(keep, json.RootElement); return pass;
        }
        finally { busy.Release(); }
    }
    private void Remember(string keep, JsonElement a) { pass = a.GetProperty("access_token").GetString()!; passFor = keep; until = Environment.TickCount64 + Math.Max(60, a.GetProperty("expires_in").GetInt32() - 300) * 1000L; }
    private async Task<JsonDocument> Ask(Dictionary<string, string> form, CancellationToken stop)
    {
        try
        {
            using var answer = await http.PostAsync(tokens + "/token", new FormUrlEncodedContent(form), stop); string text = await answer.Content.ReadAsStringAsync(stop); if (answer.IsSuccessStatusCode) return JsonDocument.Parse(text);
            if (text.Contains("invalid_grant")) throw new CloudException("SignIn"); throw new CloudException((int)answer.StatusCode >= 500 || answer.StatusCode == HttpStatusCode.TooManyRequests ? "Network" : "Refused", new HttpRequestException(text[..Math.Min(text.Length, 400)]));
        }
        catch (HttpRequestException ex) { throw new CloudException("Network", ex); }
        catch (OperationCanceledException ex) when (!stop.IsCancellationRequested) { throw new CloudException("Network", ex); }
    }
}
