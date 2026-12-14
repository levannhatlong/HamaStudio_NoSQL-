using System.Security.Claims;
using HamaStudio.Helpers;
using Microsoft.AspNetCore.Mvc;

namespace HamaStudio.Controllers.Api
{
    /// <summary>Base controller cho toàn bộ REST API dưới /api/*.</summary>
    [ApiController]
    [Produces("application/json")]
    public abstract class ApiBaseController : ControllerBase
    {
        protected readonly MongoDBContext _db = new MongoDBContext();

        protected int CurrentUserId
        {
            get
            {
                string raw = User?.FindFirstValue("uid") ?? User?.FindFirstValue("sub");
                return int.TryParse(raw, out int id) ? id : 0;
            }
        }

        protected string CurrentUsername => User?.FindFirstValue("unique_name") ?? "";
        protected string CurrentFullName => User?.FindFirstValue("name") ?? "";
        protected string CurrentRole => User?.FindFirstValue("role") ?? "";
        protected bool IsAdminUser => CurrentRole == "Admin";
    }
}
