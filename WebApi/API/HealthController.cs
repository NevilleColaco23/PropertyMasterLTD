using Microsoft.AspNetCore.Mvc;

namespace PropertyMaster.WebApi.API
{
    [Route("api/[controller]")]
    [AllowAnonymous]
    [ApiController]
    public class HealthController : ControllerBase
    {
        [HttpGet]
        public IActionResult Get()
        {
            return Ok(new
            {
                Status = "Healthy",
                Service = "WebApi",
                Timestamp = DateTime.UtcNow
            });
        }
    }
}
