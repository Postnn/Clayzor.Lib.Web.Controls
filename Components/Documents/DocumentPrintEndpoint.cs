using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Extensions;
using Clayzor.Lib.Web.Controls.Services;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

/// <summary>Статические представления, поддерживаемые источником конкретной формы.</summary>
public enum DocumentPrintKind
{
    /// <summary>Печать сохранённой карточки.</summary>
    Page,
    /// <summary>Отдельный заполненный бланк.</summary>
    Filled,
    /// <summary>Бланк без подстановки полей.</summary>
    Blank,
    /// <summary>Только изображение штрихкода.</summary>
    Barcode
}

/// <summary>Ветка обычного HTTP без запуска интерактивного приложения, JS и черновика.</summary>
public static class DocumentPrintEndpoint
{
    /// <summary>Подключается после аутентификации. Прикладной делегат читает данные на каждый запрос.</summary>
    public static void UseDocumentPrint<TComponent>(this WebApplication app,IReadOnlyCollection<string> routes,
        Func<HttpContext,DocumentEntry,DocumentPrintKind,Task<object>> read,bool separateTemplates=false)
        where TComponent:IComponent
    {
        app.Use(async (http,next)=>
        {
            var request=http.Request;
            var path=request.Path.Value??"/";
            var barcode=path.Equals("/barcode.ashx",StringComparison.OrdinalIgnoreCase);
            var template=separateTemplates && path.Equals("/dhch.ashx",StringComparison.OrdinalIgnoreCase);
            if ((!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) ||
                !barcode && !template && (!routes.Contains(path,StringComparer.OrdinalIgnoreCase) ||
                !string.Equals(request.Query["prn"],"yes",StringComparison.OrdinalIgnoreCase)))
            {
                await next(http);
                return;
            }
            http.Response.Headers.CacheControl="private, no-store";
            http.Response.Headers.ContentSecurityPolicy="script-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";
            if (http.User.Identity?.IsAuthenticated!=true)
            {
                http.Response.StatusCode=StatusCodes.Status401Unauthorized;
                return;
            }
            try
            {
                var uri=new Uri(request.GetEncodedUrl());
                var entry=DocumentEntry.Parse(uri);
                if (entry.Id<=0) throw new FormatException("Не указан код сохранённого документа.");
                var args=template ? ClayPageQuery.Parse(uri,"orientation","rpt") : [];
                if (template && !string.IsNullOrEmpty(args.GetValueOrDefault("orientation")))
                    throw new FormatException("Эта ориентация не поддерживается.");
                var kind=barcode?DocumentPrintKind.Barcode : !template?DocumentPrintKind.Page :
                    !args.ContainsKey("rpt") || args["rpt"]=="2" ? DocumentPrintKind.Filled : DocumentPrintKind.Blank;
                var model=await read(http,entry with { Print=true,Messages=!template && !barcode && entry.Messages },kind);
                if (barcode) await Results.File(DocumentBarcode.Gif(entry.Id),"image/gif").ExecuteAsync(http);
                else await new RazorComponentResult<TComponent>(model) { PreventStreamingRendering=true }.ExecuteAsync(http);
            }
            catch (FormatException error) when (!http.Response.HasStarted)
            {
                await Results.Text(error.Message,statusCode:StatusCodes.Status400BadRequest).ExecuteAsync(http);
            }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested) { }
            catch (Exception) when (!http.Response.HasStarted)
            {
                await Results.Text("Не удалось получить данные печатной формы.",statusCode:StatusCodes.Status500InternalServerError)
                    .ExecuteAsync(http);
            }
        });
    }
}
