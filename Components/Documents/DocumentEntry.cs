using System.Globalization;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

/// <summary>Однозначно разобранный адрес формы без полномочий и команды записи.</summary>
public sealed record DocumentEntry(int Id,bool Print,int? BasisId=null,int? BasisField=null,bool Messages=false)
{
    /// <summary>Только для форматирования событий, не участвует в выборе документа и полномочий.</summary>
    public TimeZoneInfo? ClientZone { get; init; }

    /// <summary>Копирование не входит в стандартный контракт. Основание принимается только для объявленного поля.</summary>
    public static DocumentEntry Parse(Uri address,IReadOnlyCollection<int>? bases=null)
    {
        var query=ClayPageQuery.Parse(address,"Id","prn","msg","docID","fieldID","CopyId","CopyDoc");
        if (query.ContainsKey("CopyId") || query.ContainsKey("CopyDoc"))
            throw new FormatException("Копирование не поддерживается.");
        int Key(string name)
        {
            if (!query.TryGetValue(name,out var value)) return 0;
            if (!int.TryParse(value.ToString(),NumberStyles.None,CultureInfo.InvariantCulture,out var id))
                throw new FormatException("Неверный код документа или поля.");
            return id;
        }
        var id=Key("Id");
        var print=string.Equals(query.GetValueOrDefault("prn"),"yes",StringComparison.OrdinalIgnoreCase);
        if (print && id==0) throw new FormatException("Для печати нужен код сохранённого документа.");
        if (!query.ContainsKey("docID") && !query.ContainsKey("fieldID"))
            return new(id,print,Messages:print && string.Equals(query.GetValueOrDefault("msg"),"yes",StringComparison.OrdinalIgnoreCase))
            {
                ClientZone=print ? DocumentTime.Resolve(ClayPageQuery.Parse(address,"tz").GetValueOrDefault("tz").ToString()) : null
            };
        var basis=Key("docID");
        var field=Key("fieldID");
        if (id!=0 || basis<=0 || field<=0 || bases?.Contains(field)!=true)
            throw new FormatException("Указанное основание неприменимо к этой форме.");
        return new(id,print,basis,field);
    }

    /// <summary>Меняет ключ один раз с сохранением контекста и виртуального каталога приложения.</summary>
    public static string Address(Uri current,int id,bool print=false,bool messages=false,TimeZoneInfo? zone=null)
    {
        if (id<=0) throw new FormatException("Не получен постоянный ключ.");
        var context=QueryHelpers.ParseQuery(current.Query)
            .Where(x=>!new[]{"id","prn","msg","tz","docID","fieldID","CopyId","CopyDoc"}.Contains(x.Key,StringComparer.OrdinalIgnoreCase))
            .SelectMany(x=>x.Value.Select(v=>new KeyValuePair<string,string?>(x.Key,v)))
            .Append(new("Id",id.ToString(CultureInfo.InvariantCulture)));
        if (print) context=context.Append(new("prn","yes"));
        if (print && zone!=null)
        {
            var name=TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id,out var iana) ? iana : zone.Id;
            context=context.Append(new("tz",name));
        }
        if (print && messages) context=context.Append(new("msg","yes"));
        return QueryHelpers.AddQueryString(current.GetLeftPart(UriPartial.Path),context);
    }
}

/// <summary>Процессный сигнал инвалидации. Не содержит документа или полей пользователя.</summary>
public sealed class DocumentChanges
{
    private readonly Lock _gate=new();
    private readonly Dictionary<Guid,(int Type,int Id,Func<Task> Read)> _windows=[];

    /// <summary>Каждый открытый экземпляр получает собственное право на отписку.</summary>
    public Guid Subscribe(int type,int id,Func<Task> read)
    {
        if (type<=0 || id<=0) throw new ArgumentOutOfRangeException(nameof(id));
        var key=Guid.NewGuid();
        lock (_gate) _windows.Add(key,(type,id,read));
        return key;
    }

    /// <summary>Удаляет только переданную аренду.</summary>
    public void Release(Guid key)
    {
        lock (_gate) _windows.Remove(key);
    }

    /// <summary>После успешной команды каждый другой заинтересованный получатель самостоятельно проверяет право и версию.</summary>
    public Task PublishAsync(int type,int id,Guid sender)
    {
        Func<Task>[] readers;
        lock (_gate) readers=[.._windows.Where(x=>x.Key!=sender && x.Value.Type==type && x.Value.Id==id)
            .Select(x=>x.Value.Read)];
        return Task.WhenAll(readers.Select(NotifyAsync));
    }

    private static async Task NotifyAsync(Func<Task> read)
    {
        try { await read(); }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or Microsoft.JSInterop.JSDisconnectedException)
        { /* Вкладка закрыта. */ }
    }
}

/// <summary>Общая регистрация из точки композиции приложения.</summary>
public static class DocumentServiceCollection
{
    /// <summary>Регистрация общей оболочки и межоконного оповещения.</summary>
    public static IServiceCollection AddDocumentEditors(this IServiceCollection services)
    {
        if (services.Any(x=>x.ServiceType==typeof(DocumentChanges)))
            throw new InvalidOperationException("Реестр документов уже зарегистрирован.");
        return services.AddSingleton<DocumentChanges>();
    }
}
