using System.Security.Principal;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Services;

/// <summary>Связывает выполнение SQL с Windows-идентичностью HTTP-запроса или Blazor circuit.</summary>
public static class ClaySqlWindowsIdentity
{
    /// <summary>Получает подтверждённую Windows-идентичность для DbManager на момент выполнения команды.</summary>
    public static async Task<WindowsIdentity?> ResolveAsync(IServiceProvider services)
    {
        if (!services.GetRequiredService<IConfiguration>().GetValue<bool>("Sql:UseWindowsImpersonation"))
            return null;

        if (OperatingSystem.IsWindows())
        {
            if (services.GetService<IHttpContextAccessor>()?.HttpContext?.User.Identity
                is WindowsIdentity { IsAuthenticated: true } httpIdentity)
                return httpIdentity;

            if (services.GetService<AuthenticationStateProvider>() is { } authentication)
            {
                var state = await authentication.GetAuthenticationStateAsync();
                if (state.User.Identity is WindowsIdentity { IsAuthenticated: true } circuitIdentity)
                    return circuitIdentity;
            }
        }

        throw new InvalidOperationException(
            "Не удалось получить WindowsIdentity текущего пользователя для подключения к SQL Server.");
    }
}
