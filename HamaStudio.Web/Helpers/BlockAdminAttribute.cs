using System;
using System.Threading.Tasks;
using HamaStudio.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace HamaStudio.Helpers
{
    /// <summary>
    /// Chặn tài khoản Quản trị viên (Admin) truy cập vào các trang / API dành cho khách hàng.
    /// Tự động điều hướng Admin về /Admin (hoặc trả JSON lỗi nếu là request AJAX/JSON).
    /// </summary>
    public class BlockAdminAttribute : ActionFilterAttribute
    {
        public override void OnActionExecuting(ActionExecutingContext context)
        {
            var session = new SessionFacade(context.HttpContext.Session);
            bool isAdmin = session["IsAdmin"] is bool flag && flag;

            if (isAdmin)
            {
                var req = context.HttpContext.Request;
                bool isAjax = string.Equals(req.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

                bool returnsJson = false;
                if (context.ActionDescriptor is ControllerActionDescriptor cad)
                {
                    var rt = cad.MethodInfo.ReturnType;
                    if (rt.IsGenericType && rt.GetGenericTypeDefinition() == typeof(Task<>))
                        rt = rt.GetGenericArguments()[0];
                    returnsJson = typeof(JsonResult).IsAssignableFrom(rt);
                }

                if (isAjax || returnsJson)
                {
                    context.Result = new JsonResult(new
                    {
                        success = false,
                        message = "Tài khoản Quản trị viên không được truy cập khu vực khách hàng. Vui lòng đăng xuất nếu muốn dùng tài khoản khách."
                    });
                }
                else
                {
                    context.Result = new RedirectToActionResult("Index", "Admin", null);
                }
                return;
            }

            base.OnActionExecuting(context);
        }
    }
}
