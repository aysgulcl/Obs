using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Obs.Models;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Obs.Data;
using Microsoft.Extensions.DependencyInjection;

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

        // Email normalizasyonu: ogrenci02@obs.local -> ogrenci2@obs.local
        private string NormalizeOgrenciEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                return email;

            var trimmedEmail = email.Trim();
            var parts = trimmedEmail.Split('@');
            if (parts.Length != 2)
                return trimmedEmail;

            var username = parts[0];
            var domain = parts[1];

            // ogrenci ile başlayan email'leri normalize et
            if (username.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase))
            {
                var numaraStr = username.Substring(7); // "ogrenci" sonrası
                if (!string.IsNullOrWhiteSpace(numaraStr))
                {
                    // Eğer numara 01, 02, 03 gibi formatındaysa, başındaki 0'ı kaldır
                    if (numaraStr.Length >= 2 && numaraStr[0] == '0' && int.TryParse(numaraStr, out var numara))
                    {
                        // 01 -> 1, 02 -> 2, 03 -> 3, ama 00 -> 0 olmalı
                        if (numara > 0)
                        {
                            numaraStr = numara.ToString();
                        }
                    }
                    return $"ogrenci{numaraStr}@{domain}";
                }
            }

            return trimmedEmail;
        }

        // POST: /Account/Login
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model)
        {
            if (ModelState.IsValid)
            {
                // Email'i trim et ve normalize et (Register ile tutarlı olmalı)
                var email = model.Email?.Trim();
                
                // Null kontrolü
                if (string.IsNullOrEmpty(email))
                {
                    ModelState.AddModelError(string.Empty, "Email adresi gereklidir.");
                    return View(model);
                }
                
                // Email'i normalize et (ogrenci01 -> ogrenci1 gibi)
                var normalizedEmail = NormalizeOgrenciEmail(email);
                
                // Önce normalize edilmiş email ile kullanıcıyı bul
                var user = await _userManager.FindByEmailAsync(normalizedEmail);
                
                // Eğer normalize edilmiş email ile bulunamazsa, orijinal email ile dene
                if (user == null && email != normalizedEmail)
                {
                    user = await _userManager.FindByEmailAsync(email);
                }
                
                // Eğer hala bulunamazsa, tüm olası versiyonları kontrol et (ogrenci1, ogrenci01, ogrenci001)
                if (user == null && email.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = email.Split('@');
                    if (parts.Length == 2)
                    {
                        var username = parts[0];
                        var domain = parts[1];
                        var numaraStr = username.Substring(7); // "ogrenci" sonrası
                        
                        if (!string.IsNullOrWhiteSpace(numaraStr) && int.TryParse(numaraStr, out var numara))
                        {
                            // ogrenci1, ogrenci01, ogrenci001 gibi tüm versiyonları dene
                            var olasıEmailler = new List<string>
                            {
                                $"ogrenci{numara}@{domain}",
                                $"ogrenci{numara:D2}@{domain}", // ogrenci01
                                $"ogrenci{numara:D3}@{domain}"  // ogrenci001
                            };
                            
                            foreach (var olasıEmail in olasıEmailler)
                            {
                                user = await _userManager.FindByEmailAsync(olasıEmail);
                                if (user != null)
                                    break;
                            }
                        }
                    }
                }
                
                if (user != null)
                {
                    // Eğer bulunan kullanıcı eski seed data öğrencisi ise (Ad ve Soyad boş veya eski isimler)
                    // Eski kaydı sil ve yeni kaydı bul
                    if (user.Email != null && user.Email.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase) && 
                        user.Email.EndsWith("@obs.local", StringComparison.OrdinalIgnoreCase))
                    {
                        // Eski seed data öğrencisi kontrolü: Ad ve Soyad boş veya eski seed data isimleri
                        var eskiSeedDataIsimleri = new[] { "Mehmet", "Ahmet", "Ali", "Veli", "Ayşe", "Fatma" };
                        var eskiSeedDataMi = (string.IsNullOrWhiteSpace(user.Ad) && string.IsNullOrWhiteSpace(user.Soyad)) ||
                                            (user.Ad != null && eskiSeedDataIsimleri.Any(isim => user.Ad.Contains(isim, StringComparison.OrdinalIgnoreCase)));
                        
                        if (eskiSeedDataMi)
                        {
                            // Eski kaydı sil
                            try
                            {
                                using var scope = HttpContext.RequestServices.CreateScope();
                                var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                                
                                var ogrenciId = user.Id;
                                
                                // Ders kayıtlarını sil
                                await context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDersKayitlari WHERE StudentId = '{ogrenciId}'");
                                
                                // AGNO kayıtlarını sil
                                try
                                {
                                    await context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDonemAGNOLari WHERE StudentId = '{ogrenciId}'");
                                }
                                catch { }
                                
                                // TÜM claims'leri sil
                                var claims = await userManager.GetClaimsAsync(user);
                                foreach (var claim in claims)
                                {
                                    await userManager.RemoveClaimAsync(user, claim);
                                }
                                
                                // TÜM rollerini kaldır
                                var roller = await userManager.GetRolesAsync(user);
                                if (roller.Any())
                                {
                                    await userManager.RemoveFromRolesAsync(user, roller);
                                }
                                
                                // TÜM login'lerini sil
                                var logins = await userManager.GetLoginsAsync(user);
                                foreach (var login in logins)
                                {
                                    await userManager.RemoveLoginAsync(user, login.LoginProvider, login.ProviderKey);
                                }
                                
                                // Kullanıcıyı Identity'den TAMAMEN sil
                                await userManager.DeleteAsync(user);
                                
                                // Şimdi yeni kaydı bul
                                user = await _userManager.FindByEmailAsync(normalizedEmail);
                                
                                // Eğer hala bulunamazsa, tüm olası versiyonları tekrar kontrol et
                                if (user == null && email.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase))
                                {
                                    var parts = email.Split('@');
                                    if (parts.Length == 2)
                                    {
                                        var username = parts[0];
                                        var domain = parts[1];
                                        var numaraStr = username.Substring(7);
                                        
                                        if (!string.IsNullOrWhiteSpace(numaraStr) && int.TryParse(numaraStr, out var numara))
                                        {
                                            var olasıEmailler = new List<string>
                                            {
                                                $"ogrenci{numara}@{domain}",
                                                $"ogrenci{numara:D2}@{domain}",
                                                $"ogrenci{numara:D3}@{domain}"
                                            };
                                            
                                            foreach (var olasıEmail in olasıEmailler)
                                            {
                                                user = await _userManager.FindByEmailAsync(olasıEmail);
                                                if (user != null && !string.IsNullOrWhiteSpace(user.Ad) && !string.IsNullOrWhiteSpace(user.Soyad))
                                                    break;
                                            }
                                        }
                                    }
                                }
                                
                                // Eğer hala eski kayıt bulunursa, null yap (giriş yapamaz)
                                if (user != null && eskiSeedDataMi)
                                {
                                    user = null;
                                }
                            }
                            catch
                            {
                                // Hata olsa bile devam et
                            }
                        }
                    }
                    
                    if (user == null)
                    {
                        ModelState.AddModelError(string.Empty, "Geçersiz giriş denemesi");
                        return View(model);
                    }
                    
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
        public async Task<IActionResult> Register(string ad, string soyad, string email, string password)
        {
            // Null kontrolü
            if (string.IsNullOrEmpty(email))
            {
                TempData["Error"] = "E-posta adresi gereklidir.";
                return View();
            }

            if (string.IsNullOrWhiteSpace(ad))
            {
                TempData["Error"] = "Ad bilgisi gereklidir.";
                return View();
            }

            if (string.IsNullOrWhiteSpace(soyad))
            {
                TempData["Error"] = "Soyad bilgisi gereklidir.";
                return View();
            }
            
            // Email'i normalize et (ogrenci02 -> ogrenci2)
            var normalizedEmail = NormalizeOgrenciEmail(email.Trim());
            
            // Normalize edilmiş email ile kullanıcıyı kontrol et
            var existingUser = await _userManager.FindByEmailAsync(normalizedEmail);
            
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
                UserName = normalizedEmail, // Normalize edilmiş email kullan
                Email = normalizedEmail, // Normalize edilmiş email kullan
                EmailConfirmed = true,
                IsApproved = false, // Admin onayı bekliyor
                RequestedRole = null, // Admin rol ataması yapacak
                Ad = ad.Trim(),
                Soyad = soyad.Trim()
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
