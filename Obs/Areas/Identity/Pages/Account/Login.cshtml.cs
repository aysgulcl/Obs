using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;

namespace Obs.Areas.Identity.Pages.Account
{
	public class LoginModel : PageModel
	{
		private readonly SignInManager<IdentityUser> _signInManager;
		private readonly UserManager<IdentityUser> _userManager;

		public LoginModel(SignInManager<IdentityUser> signInManager, UserManager<IdentityUser> userManager)
		{
			_signInManager = signInManager;
			_userManager = userManager;
		}

		[BindProperty]
		public InputModel Input { get; set; } = new();

		public string? ReturnUrl { get; set; }

		public class InputModel
		{
			[Required]
			[EmailAddress]
			public string Email { get; set; } = string.Empty;

			[Required]
			[DataType(DataType.Password)]
			public string Password { get; set; } = string.Empty;

			[Display(Name = "Beni hatırla")]
			public bool RememberMe { get; set; }
		}

		public void OnGet(string? returnUrl = null)
		{
			ReturnUrl = returnUrl ?? Url.Content("~/");
		}

		public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
		{
			ReturnUrl = returnUrl ?? Url.Content("~/");
			if (!ModelState.IsValid)
			{
				return Page();
			}

			var email = (Input.Email ?? string.Empty).Trim().ToLowerInvariant();
			var user = await _userManager.FindByEmailAsync(email);
			if (user == null)
			{
				ModelState.AddModelError(string.Empty, "Geçersiz giriş denemesi.");
				return Page();
			}

			if (await _userManager.IsLockedOutAsync(user))
			{
				ModelState.AddModelError(string.Empty, "Hesabınız geçici olarak kilitlendi. Lütfen daha sonra tekrar deneyin.");
				return Page();
			}

			var result = await _signInManager.PasswordSignInAsync(user.UserName!, Input.Password, Input.RememberMe, lockoutOnFailure: true);
			if (result.Succeeded)
			{
				if (user != null)
				{
					var roles = await _userManager.GetRolesAsync(user);
					if (roles.Contains("Admin"))
					{
						return Redirect("/Admin");
					}
					if (roles.Contains("Ogretmen"))
					{
						return Redirect("/Ogretmen");
					}
					if (roles.Contains("Ogrenci"))
					{
						return Redirect("/Ogrenci");
					}
				}
				return LocalRedirect(ReturnUrl!);
			}
			else if (result.IsLockedOut)
			{
				ModelState.AddModelError(string.Empty, "Çok fazla hatalı deneme. Hesap geçici olarak kilitlendi.");
				return Page();
			}

			ModelState.AddModelError(string.Empty, "Geçersiz giriş denemesi.");
			return Page();
		}
	}
}

