using System.Web.Mvc;
using System.Web.Routing;

namespace HamaStudio.Helpers
{
    /// <summary>
    /// Chặn tài khoản Quản trị viên (Admin) truy cập vào các trang / API dành cho khách hàng.
    /// Tự động điều hướng Admin về /Admin (hoặc trả JSON lỗi nếu là request AJAX/JSON).
    /// </summary>
    public class BlockAdminAttribute : ActionFilterAttribute
    {
        public override void OnActionExecuting(ActionExecutingContext filterContext)
        {
            var session = filterContext.HttpContext?.Session;
            bool isAdmin = session != null && session["IsAdmin"] is bool flag && flag;

            if (isAdmin)
            {
                var req = filterContext.HttpContext.Request;
                bool expectsJson = req.IsAjaxRequest() ||
                    (filterContext.ActionDescriptor is ReflectedActionDescriptor rad &&
                     typeof(JsonResult).IsAssignableFrom(rad.MethodInfo.ReturnType));

                if (expectsJson)
                {
                    filterContext.Result = new JsonResult
                    {
                        Data = new
                        {
                            success = false,
                            message = "Tài khoản Quản trị viên không được truy cập khu vực khách hàng. Vui lòng đăng xuất nếu muốn dùng tài khoản khách."
                        },
                        JsonRequestBehavior = JsonRequestBehavior.AllowGet
                    };
                }
                else
                {
                    filterContext.Result = new RedirectToRouteResult(
                        new RouteValueDictionary(new { controller = "Admin", action = "Index" })
                    );
                }
                return;
            }

            base.OnActionExecuting(filterContext);
        }
    }
}
