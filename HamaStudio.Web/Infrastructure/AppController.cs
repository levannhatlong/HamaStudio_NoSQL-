using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace HamaStudio.Infrastructure
{
    /// <summary>
    /// Controller nền cho phần giao diện MVC (Razor): cung cấp <c>Session[...]</c> giống ASP.NET MVC 5
    /// và <c>Json(...)</c> giữ nguyên tên thuộc tính (PascalCase) để JavaScript hiện có hoạt động không đổi.
    /// </summary>
    public abstract class AppController : Controller
    {
        private static readonly JsonSerializerOptions PascalJson = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            DictionaryKeyPolicy = null
        };

        private SessionFacade _session;

        protected SessionFacade Session => _session ??= new SessionFacade(HttpContext.Session);

        protected new JsonResult Json(object data) => new JsonResult(data, PascalJson);
    }
}
