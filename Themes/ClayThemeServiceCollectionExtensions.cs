using System.Security.Claims;
using Clayzor.Lib.Web.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Clayzor.Lib.Web.Controls.Themes;

/// <summary>Регистрация состояния темы, плотности и общего SQL-хранилища личного выбора.</summary>
public static class ClayThemeServiceCollectionExtensions
{
    /// <summary>Подключает scoped тему и плотность к общим настройкам Инвентаризации.</summary>
    /// <param name="services">Сервисы приложения.</param>
    /// <param name="getUser">Текущий пользователь из доверенного провайдера данного circuit.</param>
    /// <param name="defaultDensity">Плотность приложения до загрузки пользовательской настройки.</param>
    public static IServiceCollection AddInventoryThemePreferences(this IServiceCollection services,
        Func<IServiceProvider, Task<ClaimsPrincipal>> getUser,
        ClayDensityPreference defaultDensity = ClayDensityPreference.Comfortable) =>
        services.AddInventoryThemePreferences(getUser, scope => scope.GetRequiredService<ClayAppSettings>(), defaultDensity);

    /// <summary>Подключает отдельный источник настроек темы и плотности для приложения с другой бизнес-базой.</summary>
    /// <param name="services">Сервисы приложения.</param>
    /// <param name="getUser">Текущий пользователь из доверенного провайдера данного circuit.</param>
    /// <param name="getSettings">Настройки подключения к базе настроек.</param>
    /// <param name="defaultDensity">Плотность приложения до загрузки пользовательской настройки.</param>
    public static IServiceCollection AddInventoryThemePreferences(this IServiceCollection services,
        Func<IServiceProvider, Task<ClaimsPrincipal>> getUser,
        Func<IServiceProvider, ClayAppSettings> getSettings,
        ClayDensityPreference defaultDensity = ClayDensityPreference.Comfortable)
    {
        services.AddScoped<ClayThemeState>();
        services.AddScoped(scope => new InventoryThemePreferenceStore(
            () => getUser(scope), getSettings(scope), scope.GetService<Clayzor.Lib.DALC.DbManager>()));
        services.AddScoped<IClayThemePreferenceStore>(scope => scope.GetRequiredService<InventoryThemePreferenceStore>());
        services.AddScoped<IClayDensityPreferenceStore>(scope => scope.GetRequiredService<InventoryThemePreferenceStore>());
        services.AddScoped(scope => new ClayDensityState(
            scope.GetRequiredService<ILogger<ClayDensityState>>(),
            scope.GetService<IClayDensityPreferenceStore>(),
            defaultDensity));
        return services;
    }
}
