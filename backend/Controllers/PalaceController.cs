using Microsoft.AspNetCore.Mvc;

namespace Dotnetdashboard.Controllers
{
    public class PalaceController : Controller
    {
        [HttpGet("/Palace")]
        public IActionResult Index()
        {
            return View();
        }

        [HttpGet("/Palace/Suites")]
        public IActionResult Suites()
        {
            return View();
        }

        [HttpGet("/Palace/Room")]
        public IActionResult Room()
        {
            return View();
        }

        [HttpGet("/Palace/Dining")]
        public IActionResult Dining()
        {
            return View();
        }

        [HttpGet("/Palace/Dining/Signature")]
        public IActionResult DiningDetail()
        {
            return View();
        }

        [HttpGet("/Palace/Wellness")]
        public IActionResult Wellness()
        {
            return View();
        }

        [HttpGet("/Palace/Experiences")]
        public IActionResult Experiences()
        {
            return View();
        }

        [HttpGet("/Palace/Events")]
        public IActionResult Events()
        {
            return View();
        }

        [HttpGet("/Palace/Gallery")]
        public IActionResult Gallery()
        {
            return View();
        }

        [HttpGet("/Palace/About")]
        public IActionResult About()
        {
            return View();
        }

        [HttpGet("/Palace/Contact")]
        public IActionResult Contact()
        {
            return View();
        }
    }
}
