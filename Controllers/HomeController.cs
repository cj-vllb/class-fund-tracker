using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ClassFundTracker.Models;

namespace ClassFundTracker.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        return View();
    }

    // About Us: open to everyone (signed in or not), so the link in the top bar always works.
    [AllowAnonymous]
    public IActionResult About()
    {
        return View();
    }

    // Privacy Policy: open to everyone, so the links on the landing page and the registration form work before sign-in.
    [AllowAnonymous]
    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
