using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Obs.Models;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;

namespace Obs.Controllers
{
    public class AccountController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly ILogger<AccountController> _logger;

        public AccountController(
            UserManager<ApplicationUser> userManager, 
            SignInManager<ApplicationUser> signInManager,
            ILogger<AccountController> logger)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
        }

        // GET: /Account/Login
        [HttpGet]
        public IActionResult Login()
        {
            return View();
        }

        // POST: /Account/Login
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email);
                if (user != null)
                {
                    // Onay kontrolü
                    if (!user.IsApproved)
                    {
                        ModelState.AddModelError(string.Empty, "Hesabınızın onaylanması için admin onayı gerekmektedir. Lütfen admin onayını bekleyin.");
                        return View(model);
                    }

                    var result = await _signInManager.PasswordSignInAsync(user, model.Password, false, false);
                    if (result.Succeeded)
                    {
                        // Kullanıcının rollerini kontrol et ve yönlendir
                        if (await _userManager.IsInRoleAsync(user, "Admin"))
                        {
                            return RedirectToAction("Index", "Admin");
                        }
                        else if (await _userManager.IsInRoleAsync(user, "Ogretmen"))
                        {
                            return RedirectToAction("Index", "Ogretmen");
                        }
                        else if (await _userManager.IsInRoleAsync(user, "Ogrenci"))
                        {
                            return RedirectToAction("Index", "Ogrenci");
                        }

                        return RedirectToAction("Index", "Home");
                    }
                }
                ModelState.AddModelError(string.Empty, "Geçersiz giriş denemesi");
            }
            return View(model);
        }

        // GET: /Account/Register
        [HttpGet]
        public IActionResult Register()
        {
            return View();
        }

        // POST: /Account/Register
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(string email, string password)
        {
            var existingUser = await _userManager.FindByEmailAsync(email);
            if (existingUser != null)
            {
                if (existingUser.IsApproved)
                {
                    TempData["Error"] = "Bu e-posta adresi ile zaten kayıt yapılmış.";
                }
                else
                {
                    TempData["Error"] = "Bu e-posta adresi ile kayıt yapılmış ancak henüz admin tarafından onaylanmamış. Lütfen admin onayını bekleyin.";
                }
                return View();
            }

            var newUser = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                IsApproved = false, // Admin onayı bekliyor
                RequestedRole = null // Admin rol ataması yapacak
            };

            var result = await _userManager.CreateAsync(newUser, password);
            if (result.Succeeded)
            {
                // Rol ataması yapılmıyor, admin onayı ve rol ataması bekleniyor
                TempData["Success"] = "Kayıt başarılı. Hesabınızın onaylanması ve rol ataması için admin onayı gerekmektedir. Lütfen onay sonrası giriş yapın.";
                return RedirectToAction("Login");
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }
            return View();
        }

        // POST: /Account/Logout
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            _logger.LogInformation("Kullanıcı çıkış yaptı.");
            return RedirectToAction("Login", "Account");
        }

        // GET: /Account/AccessDenied
        [HttpGet]
        public IActionResult AccessDenied(string? returnUrl = null)
        {
            ViewBag.ReturnUrl = returnUrl;
            return View();
        }
    }
}
