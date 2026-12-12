using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;

namespace ContosoUniversity.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class ValuesController : ControllerBase
    {
        [HttpGet]
        public ActionResult<IEnumerable<string>> Get()
        {
            // Preserve the local response shape without returning environment values.
            return new[]
            {
                "value1", "value2", "VARIABLE [REGION_NAME] NOT FOUND",
                "VARIABLE [DBHOST] NOT FOUND", "VARIABLE [DBNAME] NOT FOUND"
            };
        }
    }
}