using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// What is shown when a page can't be opened, in place of the engine's own page.
static class ErrorPage
{
    public static async Task Show(CoreWebView2 core, CoreWebView2WebErrorStatus status, int http)
    {
        var (title, text) = status switch
        {
            _ when http == 404 => ("Esta página no existe", "Puede que la hayan borrado o que la dirección esté mal escrita."),
            _ when http >= 400 => ("La página ha dado un error", $"El sitio ha respondido con el error {http}. Prueba otra vez dentro de un rato."),
            CoreWebView2WebErrorStatus.OperationCanceled or CoreWebView2WebErrorStatus.ConnectionAborted => (null, null), // stopped, or turned into a download
            CoreWebView2WebErrorStatus.HostNameNotResolved => ("No encontramos esa página", "Comprueba que la dirección esté bien escrita y que tengas conexión a Internet."),
            CoreWebView2WebErrorStatus.Disconnected => ("Te has quedado sin conexión", "Revisa el wifi o el cable de red y vuelve a intentarlo."),
            CoreWebView2WebErrorStatus.Timeout => ("La página tarda demasiado", "Puede estar saturada. Espera un momento y vuelve a intentarlo."),
            CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or CoreWebView2WebErrorStatus.CertificateExpired or CoreWebView2WebErrorStatus.CertificateRevoked
                or CoreWebView2WebErrorStatus.CertificateIsInvalid or CoreWebView2WebErrorStatus.ClientCertificateContainsErrors
                => ("Esta página no es segura", "No puede demostrar que es quien dice ser, así que no la hemos abierto. No escribas en ella contraseñas ni datos."),
            _ => ("No se ha podido abrir la página", "El sitio no responde o ha cortado la conexión."),
        };
        if (title == null) return;
        try
        {
            // Most sites answer with an error page of their own, which stays. Only the engine's stand-in is replaced.
            if (http > 0 && await core.ExecuteScriptAsync("document.getElementById('main-frame-error') != null") != "true") return;
            var html = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "home", "error.html"));
            await core.ExecuteScriptAsync($$"""
                document.documentElement.innerHTML = {{JsonSerializer.Serialize(html)}};
                document.title = {{JsonSerializer.Serialize(title)}};
                document.querySelector('h1').textContent = {{JsonSerializer.Serialize(title)}};
                document.querySelector('p').textContent = {{JsonSerializer.Serialize(text)}};
                document.querySelector('code').textContent = {{JsonSerializer.Serialize(Browser.HostOf(core.Source))}};
                document.querySelector('button').onclick = () => location.replace({{JsonSerializer.Serialize(core.Source)}});
                """);
        }
        catch (Exception) { } // the tab was closed meanwhile
    }
}
