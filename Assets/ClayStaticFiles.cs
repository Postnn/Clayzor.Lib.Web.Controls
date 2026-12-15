using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Clayzor.Lib.Web.Controls;

/// <summary>Подключение статики приложения и ресурсов сторонних библиотек.</summary>
public static class ClayStaticFiles
{
    /// <summary>Сохраняет пути _content для импортов Blazor и CSS в виртуальных приложениях IIS.</summary>
    public static void UseClayStaticFiles(this WebApplication app)
    {
        var path = app.Configuration["ClayLibraries:Directory"];
        if (!string.IsNullOrWhiteSpace(path))
        {
            var provider = new PhysicalFileProvider(path);
            app.Lifetime.ApplicationStopped.Register(provider.Dispose);
            app.UseStaticFiles(new StaticFileOptions { FileProvider = provider, RequestPath = "/_content" });
        }
        app.UseStaticFiles();
    }
}
