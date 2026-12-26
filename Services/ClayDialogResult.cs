using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace Clayzor.Lib.Web.Controls.Services;

/// <summary>Типизированный ответ одного ожидаемого межоконного вызова.</summary>
public sealed record ClayDialogMessage(string Kind, string Control, string? Value = null,
    string? ValueText = null, bool Multiple = false);

/// <summary>Привязывает ключ вызова к оператору, окну и назначению. Ключ выдаёт только вызывающая форма.</summary>
public sealed class ClayDialogRegistry(TimeProvider clock)
{
    private sealed record Registration(string Owner, string Control, string? Grid, DateTimeOffset Expires,
        Func<ClayDialogMessage, Task> Receive);
    private readonly ConcurrentDictionary<string, Registration> _requests = new();
    private sealed record Receipt(string Owner, string Digest, DateTimeOffset Expires)
    {
        internal readonly TaskCompletionSource<bool> Ack = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private readonly ConcurrentDictionary<string, Receipt> _receipts = new();

    /// <summary>Повтор того же POST возвращает подтверждение без второго вызова получателя.</summary>
    public async Task<bool> DeliverConfirmedAsync(string owner, string key, ClayDialogMessage message)
    {
        if (message.Kind is not ("select" or "focus")) return await DeliverAsync(owner,key,message);
        var now = clock.GetUtcNow();
        if (!_receipts.TryGetValue(key,out var receipt))
        {
            if (!_requests.TryGetValue(key,out var request) || request.Expires <= now ||
                request.Control != message.Control || !string.Equals(request.Owner,owner,StringComparison.OrdinalIgnoreCase))
                return false;
            var candidate = new Receipt(owner,Digest(message),request.Expires);
            receipt = _receipts.GetOrAdd(key,candidate);
            if (ReferenceEquals(receipt,candidate))
            {
                try
                {
                    var accepted = await DeliverAsync(owner,key,message);
                    receipt.Ack.TrySetResult(accepted);
                    return accepted;
                }
                catch
                {
                    receipt.Ack.TrySetResult(false);
                    throw;
                }
            }
        }
        return receipt.Expires > now && string.Equals(receipt.Owner,owner,StringComparison.OrdinalIgnoreCase) &&
            receipt.Digest == Digest(message) && await receipt.Ack.Task;

        static string Digest(ClayDialogMessage item) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
    }

    /// <summary>Регистрирует адрес из доверенного контекста родительского компонента.</summary>
    public string Register(string owner, string control, string? grid, Func<ClayDialogMessage, Task> receive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(control);
        var now = clock.GetUtcNow();
        foreach (var pair in _receipts)
            if (pair.Value.Expires <= now) _receipts.TryRemove(pair.Key,out _);
        foreach (var pair in _requests)
            if (pair.Value.Expires <= now) _requests.TryRemove(pair.Key, out _);
        var key = Guid.NewGuid().ToString("N");
        _requests[key] = new(owner, control, grid, now.AddMinutes(30), receive);
        return key;
    }

    /// <summary>Закрывает адрес при уничтожении владельца.</summary>
    public void Release(string key) => _requests.TryRemove(key, out _);

    /// <summary>Доставляет результат только ожидающему контролу. Повторный ответ не доставляется.</summary>
    public async Task<bool> DeliverAsync(string owner, string key, ClayDialogMessage message)
    {
        if (!_requests.TryGetValue(key, out var request) || request.Expires <= clock.GetUtcNow() ||
            !string.Equals(request.Owner, owner, StringComparison.OrdinalIgnoreCase)) return false;
        switch (message.Kind)
        {
            case "GridRefresh":
                if (string.IsNullOrEmpty(request.Grid) || request.Grid != message.Control) return false;
                break;
            case "refreshForce":
                return message.Control == "window";
            case "error":
                if (message.Control != "window") return false;
                break;
            case "clientName":
                if (message.Control != request.Control) return false;
                break;
            case "pageclose":
                if (message.Control != "window") return false;
                if (!_requests.TryRemove(key, out _)) return false;
                break;
            case "checksimilar":
                if (message.Control != key || !_requests.TryRemove(key, out _)) return false;
                break;
            case "select":
            case "focus":
                if (message.Control != request.Control || !_requests.TryRemove(key, out _)) return false;
                break;
            default:
                return false;
        }
        await request.Receive(message);
        return true;
    }
}

/// <summary>Совместимость форм V4 с адресным и прокси-возвратом.</summary>
public static class ClayDialogResult
{
    /// <summary>Регистрирует обработчик совместимости.</summary>
    public static void MapClayDialogResult(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMethods("/DialogResult.ashx", ["GET", "POST"], HandleAsync).RequireAuthorization();

    private static bool Trusted(Uri site, Uri target, IConfiguration config) =>
        target.Scheme is "http" or "https" && target.UserInfo.Length == 0 &&
        (site.GetLeftPart(UriPartial.Authority).Equals(target.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)
         || config.GetSection("ClayDialog:TrustedOrigins").GetChildren().Any(item =>
             string.Equals(item.Value?.TrimEnd('/'), target.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Отправляет результат старой форме или завершает самостоятельное окно.</summary>
    public static ValueTask<bool> ReturnAsync(IJSRuntime js, NavigationManager navigation, IConfiguration config,
        object value, bool multiple)
    {
        var address = new Uri(navigation.Uri);
        var query = QueryHelpers.ParseQuery(address.Query);
        var callback = query.GetValueOrDefault("callbackUrl").ToString();
        var key = query.GetValueOrDefault("callbackkey").ToString();
        var control = query.GetValueOrDefault("control").ToString();
        if (callback.Length == 0 && key.Length == 0)
            return js.InvokeAsync<bool>("clayDialogResult.finish", null, control, key, multiple, value);
        if (callback.Length == 0) callback = "DialogResult.ashx";
        if (!Uri.TryCreate(new Uri(navigation.BaseUri), callback, out var target) || !Trusted(address, target, config)
            || !target.AbsolutePath.EndsWith("/DialogResult.ashx", StringComparison.OrdinalIgnoreCase)
            || target.Fragment.Length != 0) return ValueTask.FromResult(false);
        var targetParameters = QueryHelpers.ParseQuery(target.Query);
        if (key.Length == 0) key = targetParameters.GetValueOrDefault("callbackkey").ToString();
        if (control.Length == 0) control = targetParameters.GetValueOrDefault("control").ToString();
        return js.InvokeAsync<bool>("clayDialogResult.finish", target.AbsoluteUri, control, key, multiple, value);
    }

    private static string Decode(string text)
    {
        // JavaScript escape() использует %uXXXX для кириллицы и %XX для Latin-1.
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%' && i + 2 < text.Length)
            {
                var unicode = text[i + 1] == 'u';
                int length = unicode ? 4 : 2;
                int start = i + (unicode ? 2 : 1);
                if (start + length <= text.Length && ushort.TryParse(text.AsSpan(start, length),
                    System.Globalization.NumberStyles.AllowHexSpecifier, null, out var code))
                {
                    result.Append((char)code);
                    i = start + length - 1;
                    continue;
                }
            }
            result.Append(text[i]);
        }
        return result.ToString();
    }

    private sealed record Signal(string? Cmd, string? Idp, string? GridId);

    /// <summary>Обрабатывает команды V4 без исполнения переданного JavaScript.</summary>
    public static async Task<IResult> HandleAsync(HttpContext context, ClayDialogRegistry registry,
        IConfiguration config, ILogger<ClayDialogRegistry> logger, CancellationToken ct)
    {
        var request = context.Request;
        context.Response.Headers.CacheControl = "no-store";
        if (context.User.Identity is not { IsAuthenticated: true, Name: { Length: > 0 } owner })
            return Results.Unauthorized();
        if (request.ContentLength > 262144) return Results.StatusCode(413);
        var form = request.HasFormContentType ? await request.ReadFormAsync(ct) : null;
        string Read(string name) => form?.ContainsKey(name) == true ? form[name].ToString() : request.Query[name].ToString();
        if (Read("version").Length > 0)
        {
            var v = typeof(ClayDialogResult).Assembly.GetName().Version!;
            return Results.Json(new { v.Major, v.Minor, v.Build, v.Revision, v.MajorRevision, v.MinorRevision },
                new JsonSerializerOptions { PropertyNamingPolicy = null });
        }
        if (request.Headers.Origin.Count > 0 &&
            (!Uri.TryCreate(request.Headers.Origin.ToString(), UriKind.Absolute, out var origin) ||
             !Trusted(new Uri($"{request.Scheme}://{request.Host}"), origin, config)))
            return Results.StatusCode(403);

        IResult Missing() => Results.Text("Не найден адресат сообщения.", statusCode: 404);
        var signal = Read("signal");
        if (signal.Length > 0)
        {
            var encoded = request.QueryString.Value?.TrimStart('?').Split('&').FirstOrDefault(s => !s.Contains('='));
            try
            {
                var data = JsonSerializer.Deserialize<Signal>(encoded == null ? signal : WebUtility.UrlDecode(encoded),
                    JsonSerializerOptions.Web);
                if (data is not { Cmd: "GridRefresh", Idp.Length: > 0, GridId.Length: > 0 } ||
                    !await registry.DeliverAsync(owner, data.Idp, new("GridRefresh", data.GridId))) return Missing();
                return Results.Text("Сообщение получено и обработано!");
            }
            catch (JsonException) { return Missing(); }
        }

        if (!HttpMethods.IsPost(request.Method) || form == null) return Results.BadRequest();
        var key = Read("callbackKey");
        var control = Read("control");
        var command = Read("command");
        string? value = form.ContainsKey("value") ? Read("value") : null;
        var label = Read("valueText");
        if (Read("escaped") == "1")
        {
            value = value == null ? null : Decode(value);
            label = Decode(label);
        }
        if (!form.ContainsKey("callbackKey") && !request.Query.ContainsKey("callbackKey"))
        {
            if (value == null) return Results.BadRequest();
            var payload = JsonSerializer.Serialize(Read("escaped") == "1" ? value : Decode(value));
            return Results.Content($$"""
                <!doctype html><meta charset="utf-8"><script>
                const openerWindow = window.opener || window.parent.opener;
                const manager = openerWindow?.$?.v4_windowManager;
                if (manager && !openerWindow.closed) {
                    manager.closeDialogEx(window.parent, {{payload}});
                    window.close();
                }
                </script>
                """, "text/html; charset=utf-8");
        }

        if (key.Length == 0 || control.Length == 0) return Results.BadRequest();
        ClayDialogMessage message;
        if (control == "window" && command is "pageclose" or "refreshForce" or "error")
            message = new(command, control);
        else if (Read("clientname") is { Length: > 0 } client)
            message = new("clientName", control, client);
        else if (value is null or "0")
            message = new("focus", control);
        else if (key == control && command.Equals("checksimilar", StringComparison.OrdinalIgnoreCase))
            message = new("checksimilar", control, value);
        else
        {
            try
            {
                using var json = JsonDocument.Parse(value);
                if (json.RootElement.ValueKind != JsonValueKind.Array) return Results.BadRequest();
                foreach (var row in json.RootElement.EnumerateArray())
                    if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("value", out var id) ||
                        id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) return Results.BadRequest();
            }
            catch (JsonException) { return Results.BadRequest(); }
            message = new("select", control, value, label, Read("multiReturn") == "2" ||
                string.Equals(Read("multiReturn"), "true", StringComparison.OrdinalIgnoreCase));
        }
        var accepted = HttpMethods.IsPost(request.Method) && request.Headers["X-Clay-Confirm"] == "1"
            ? await registry.DeliverConfirmedAsync(owner, key, message)
            : await registry.DeliverAsync(owner, key, message);
        if (!accepted) return Missing();
        if (message.Kind == "error") logger.LogWarning("Клиент сообщил об ошибке в окне V4.");
        return Results.Text("OK");
    }
}
