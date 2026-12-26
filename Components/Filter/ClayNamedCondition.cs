namespace Clayzor.Lib.Web.Controls.Components.Filter;

/// <summary>Ссылка на разрешённое серверное условие. Подпись не входит в сохраняемый фильтр.</summary>
public sealed record ClayNamedCondition(string Kind, int Id, string? Caption = null) : IClayFilterNode
{
    /// <summary>Подпись для описания восстановленного фильтра.</summary>
    public string Label => Caption ?? $"Условие №{Id}";

    IClayFilterNode IClayFilterNode.Clone() => this;
}
