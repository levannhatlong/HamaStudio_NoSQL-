using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace HamaStudio.Services
{
    /// <summary>Chỉ hiển thị ổ khóa (Bearer) cho các endpoint có [Authorize].</summary>
    public class AuthorizeOperationFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            var attrs = context.MethodInfo.DeclaringType.GetCustomAttributes(true)
                .Union(context.MethodInfo.GetCustomAttributes(true))
                .OfType<AuthorizeAttribute>()
                .ToList();

            bool allowAnonymous = context.MethodInfo.GetCustomAttributes(true).OfType<AllowAnonymousAttribute>().Any();
            if (!attrs.Any() || allowAnonymous) return;

            var roles = attrs.Where(a => !string.IsNullOrEmpty(a.Roles)).Select(a => a.Roles).Distinct().ToList();
            if (roles.Any())
            {
                operation.Description = (operation.Description ?? "") +
                    "\n\n**Yêu cầu quyền:** `" + string.Join("`, `", roles) + "`";
            }

            operation.Responses.TryAdd("401", new OpenApiResponse { Description = "Chưa đăng nhập hoặc token không hợp lệ" });
            operation.Responses.TryAdd("403", new OpenApiResponse { Description = "Không đủ quyền truy cập" });

            operation.Security = new List<OpenApiSecurityRequirement>
            {
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = new List<string>()
                }
            };
        }
    }
}
