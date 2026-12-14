using Microsoft.AspNetCore.Mvc.Razor;

namespace HamaStudio.Infrastructure
{
    /// <summary>
    /// Lớp nền cho Razor view: cho phép dùng <c>Session["Key"]</c> trong view như ASP.NET MVC 5.
    /// </summary>
    public abstract class HamaRazorPage<TModel> : RazorPage<TModel>
    {
        private SessionFacade _session;

        public SessionFacade Session => _session ??= new SessionFacade(Context.Session);
    }
}
