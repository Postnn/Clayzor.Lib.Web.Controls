using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.JSInterop;

namespace Clayzor.Lib.Web.Controls.Services;

/// <summary>Ожидание одного результата адресного диалога в вызывающем окне.</summary>
public sealed class ClayDialogRequest
{
    private readonly TaskCompletionSource<ClayDialogMessage?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _key;

    /// <summary>Отмена при закрытии именно того окна, которое открыло приложение.</summary>
    [JSInvokable]
    public void Closed(string key)
    {
        if (key == _key) _completion.TrySetResult(null);
    }

    /// <summary>Выдаёт одноразовый ключ, освобождает регистрацию после доставки, закрытия или отмены.</summary>
    public static async Task<ClayDialogMessage?> OpenAsync(ClayDialogRegistry registry, IJSRuntime js,
        NavigationManager navigation, string owner, string control, string url, CancellationToken token)
    {
        var request = new ClayDialogRequest();
        using var reference = DotNetObjectReference.Create(request);
        request._key = registry.Register(owner, control, null, message =>
        {
            if (message.Kind is "focus" or "pageclose" or "select" or "checksimilar")
                request._completion.TrySetResult(message);
            return Task.CompletedTask;
        });
        try
        {
            var target = QueryHelpers.AddQueryString(url, new Dictionary<string, string?>
            {
                ["control"] = control, ["callbackkey"] = request._key, ["mvc"] = "1",
                ["callbackUrl"] = navigation.ToAbsoluteUri("DialogResult.ashx").AbsoluteUri
            });
            if (!await js.InvokeAsync<bool>("clayDialogResult.open", token, target, request._key, reference))
                return null;
            var result = await request._completion.Task.WaitAsync(TimeSpan.FromMinutes(30), token);
            if (result?.Kind == "focus") await js.InvokeVoidAsync("clayDialogResult.focus", token, control);
            return result;
        }
        catch (TimeoutException) { return null; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        finally { registry.Release(request._key); }
    }
}
