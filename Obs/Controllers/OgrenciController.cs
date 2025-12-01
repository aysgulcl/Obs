using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Obs.Models;
using Obs.Data;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using System.Collections.Generic;

namespace Obs.Controllers
{
	[Authorize(Roles = "Ogrenci")]
	public class OgrenciController : Controller
	{
		private readonly UserManager<ApplicationUser> _userManager;
		private readonly ApplicationDbContext _context;

		public OgrenciController(UserManager<ApplicationUser> userManager, ApplicationDbContext context)
		{
			_userManager = userManager;
			_context = context;
		}

		public async Task<IActionResult> Index()
		{
			var user = await _userManager.GetUserAsync(User);
			if (user != null)
			{
				// Email'den öğrenci numarasını çıkar
				var ogrenciNo = "Tanımlı Değil";
				if (!string.IsNullOrEmpty(user.Email))
				{
					// ogrenci@obs.local veya ogrenci01@obs.local formatından numarayı çıkar
					var emailParts = user.Email.Split('@');
					if (emailParts.Length > 0)
					{
						var username = emailParts[0];
						if (username.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase))
						{
							var numara = username.Substring(7); // "ogrenci" sonrası
							if (string.IsNullOrEmpty(numara))
							{
								ogrenciNo = "0001"; // ogrenci@obs.local için
							}
							else
							{
								ogrenciNo = numara.PadLeft(4, '0'); // 01 -> 0001 formatına çevir
							}
						}
						else
						{
							ogrenciNo = username;
						}
					}
				}

				// Ad ve Soyad için örnek isimler (öğrenci numarasına göre)
				var ogrenciNumarasi = 0;
				if (int.TryParse(ogrenciNo, out var num))
				{
					ogrenciNumarasi = num;
				}

				var adlar = new[] { "Ahmet", "Mehmet", "Ayşe", "Fatma", "Ali", "Zeynep", "Mustafa", "Elif", "Emre", "Selin", 
					"Can", "Deniz", "Burak", "Ceren", "Kerem", "Seda", "Onur", "Gizem", "Berk", "Melis" };
				var soyadlar = new[] { "Yılmaz", "Kaya", "Demir", "Şahin", "Çelik", "Yıldız", "Yıldırım", "Öztürk", "Aydın", "Özdemir",
					"Arslan", "Doğan", "Kılıç", "Aslan", "Çetin", "Koç", "Şimşek", "Polat", "Özkan", "Kurt" };

				var ad = adlar[ogrenciNumarasi % adlar.Length];
				var soyad = soyadlar[ogrenciNumarasi % soyadlar.Length];

				ViewBag.OgrenciNo = ogrenciNo;
				ViewBag.Ad = ad;
				ViewBag.Soyad = soyad;
				ViewBag.Sinif = user.Sinif ?? "Tanımlı Değil";
			}
			return View();
		}

		public async Task<IActionResult> Derslerim()
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğrencinin kayıt olduğu dersleri getir
			var kayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id)
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ThenBy(k => k.DersProgramiId)
				.ToListAsync();

			// Ders programı bilgilerini getir
			var dersProgramiIds = kayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Öğretmen bilgilerini getir
			var ogretmenIds = dersProgramlari.Select(d => d.OgretmenId).Distinct().ToList();
			var ogretmenDict = new Dictionary<string, ApplicationUser>();
			foreach (var ogretmenId in ogretmenIds)
			{
				var ogretmen = await _userManager.FindByIdAsync(ogretmenId);
				if (ogretmen != null)
				{
					ogretmenDict[ogretmenId] = ogretmen;
				}
			}

			// Ders bilgilerini hazırla (eski dummy dersleri filtrele)
			var derslerim = kayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.Select(k => new
				{
					DersAdi = dersMap[k.DersProgramiId].DersAdi,
					Kredi = k.Kredi,
					OgretmenEmail = ogretmenDict.ContainsKey(dersMap[k.DersProgramiId].OgretmenId) 
						? ogretmenDict[dersMap[k.DersProgramiId].OgretmenId].Email 
						: "Bilinmiyor",
					AkademikYil = k.AkademikYil,
					Donem = k.Donem,
					DonemAd = k.Donem == 1 ? "Güz" : "Bahar",
					IsSecmeli = k.IsSecmeli
				})
				.ToList() // Önce belleğe çek (Regex için)
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını filtrele
				.OrderByDescending(d => d.AkademikYil)
				.ThenByDescending(d => d.Donem)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Dersleri akademik yıl ve döneme göre grupla
			var derslerGrup = derslerim
				.GroupBy(d => new { d.AkademikYil, d.Donem, d.DonemAd })
				.OrderByDescending(g => g.Key.AkademikYil)
				.ThenByDescending(g => g.Key.Donem)
				.Select(g => new
				{
					AkademikYil = g.Key.AkademikYil,
					Donem = g.Key.Donem,
					DonemAd = g.Key.DonemAd,
					Dersler = g.ToList(),
					ToplamKredi = g.Sum(d => d.Kredi)
				})
				.ToList();

			// Toplam kredi hesapla
			var toplamKredi = derslerim.Sum(d => d.Kredi);

			ViewBag.Derslerim = derslerim;
			ViewBag.DerslerGrup = derslerGrup;
			ViewBag.ToplamKredi = toplamKredi;
			ViewBag.Bolum = user.Bolum;
			ViewBag.Sinif = user.Sinif;

			return View();
		}

		public async Task<IActionResult> NotBilgilerim()
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğrencinin tüm ders kayıtlarını getir (ham not ve harf notu ile birlikte)
			var kayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id)
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ToListAsync();

			// Ders programı bilgilerini de getir
			var dersProgramiIds = kayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Her ders için vize ve final ortalamalarını hesapla
			var dersOrtalamalari = new Dictionary<int, (double? VizeOrtalama, double? FinalOrtalama, int VizeSayisi, int FinalSayisi)>();
			
			foreach (var dersProgramiId in dersProgramiIds)
			{
				var dersKayitlari = kayitlar.Where(k => k.DersProgramiId == dersProgramiId).ToList();
				var vizeNotlar = dersKayitlari.Where(k => k.VizeNot.HasValue).Select(k => k.VizeNot!.Value).ToList();
				var finalNotlar = dersKayitlari.Where(k => k.FinalNot.HasValue).Select(k => k.FinalNot!.Value).ToList();
				
				var vizeOrtalama = vizeNotlar.Any() ? vizeNotlar.Average() : (double?)null;
				var finalOrtalama = finalNotlar.Any() ? finalNotlar.Average() : (double?)null;
				
				dersOrtalamalari[dersProgramiId] = (vizeOrtalama, finalOrtalama, vizeNotlar.Count, finalNotlar.Count);
			}

			// ViewModel oluştur ve ders adına göre sırala (eski dummy dersleri filtrele)
			var notlar = kayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.Select(k => new
				{
					DersAdi = dersMap[k.DersProgramiId].DersAdi,
					DersProgramiId = k.DersProgramiId,
					AkademikYil = k.AkademikYil,
					Donem = k.Donem == 1 ? "Güz" : "Bahar",
					VizeNot = k.VizeNot,
					FinalNot = k.FinalNot,
					HamNot = k.HamNot,
					HarfNotu = k.HarfNotu ?? "-",
					Kredi = k.Kredi,
					IsSecmeli = k.IsSecmeli,
					Durum = k.Durum
				})
				.ToList() // Önce belleğe çek (Regex için)
				.Where(n => !n.DersAdi.StartsWith("Ders ") && 
				           !(n.DersAdi.Length <= 5 && Regex.IsMatch(n.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(n.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını filtrele
				.OrderBy(n => n.DersAdi)
				.ToList();

			ViewBag.Notlar = notlar;
			ViewBag.DersOrtalamalari = dersOrtalamalari;
			ViewBag.UserEmail = user.Email;

			return View();
		}

		public async Task<IActionResult> DersProgrami()
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğrencinin bölümü ve sınıfına göre ders programlarını getir
			// Eski dummy dersleri hariç tut (Ders 1.2, 1.3, 2.1 gibi)
			var dersProgramlari = new List<DersProgrami>();
			
			if (!string.IsNullOrEmpty(user.Bolum) && !string.IsNullOrEmpty(user.Sinif))
			{
				// Önce veritabanından çek, sonra bellekte filtrele
				var tumDersler = await _context.DersProgramlari
					.Where(d => d.Bolum == user.Bolum && 
					           d.Sinif == user.Sinif && 
					           !string.IsNullOrEmpty(d.Gun) && 
					           !string.IsNullOrEmpty(d.Saat))
					.ToListAsync();

				// Eski dummy dersleri filtrele - bellekte
				dersProgramlari = tumDersler
					.Where(d => !d.DersAdi.StartsWith("Ders ") && 
					           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
					           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını filtrele
					.OrderBy(d => d.Gun)
					.ThenBy(d => d.Saat)
					.ToList();
			}

			// Öğretmen bilgilerini getir
			var ogretmenDict = new Dictionary<string, string>();
			foreach (var program in dersProgramlari)
			{
				if (!ogretmenDict.ContainsKey(program.OgretmenId))
				{
					var ogretmen = await _userManager.FindByIdAsync(program.OgretmenId);
					ogretmenDict[program.OgretmenId] = ogretmen != null ? ogretmen.Email : "Bilinmiyor";
				}
			}

			ViewBag.DersProgramlari = dersProgramlari;
			ViewBag.OgretmenDict = ogretmenDict;
			ViewBag.Bolum = user.Bolum;
			ViewBag.Sinif = user.Sinif;

			return View();
		}


		public IActionResult Duyurular()
		{
			return View();
		}

		public IActionResult Danismanim()
		{
			return View();
		}

		public async Task<IActionResult> HesapAyarlari()
		{
			var user = await _userManager.GetUserAsync(User);
			ViewBag.UserEmail = user?.Email;
			return View();
		}

		public async Task<IActionResult> DersAlma(int? donem, int? akademikYil)
		{
			try
			{
				var user = await _userManager.GetUserAsync(User);
				if (user == null)
				{
					return RedirectToAction("Login", "Account");
				}

				if (string.IsNullOrWhiteSpace(user.Bolum) || string.IsNullOrWhiteSpace(user.Sinif))
				{
					// Bölüm ve sınıf bilgisi yoksa, sayfayı göster ama uyarı mesajı ile
					ViewBag.ErrorMessage = "Ders alma işlemi için bölüm ve sınıf bilgilerinizin tanımlı olması gerekir. Lütfen Hesap Ayarları sayfasından bilgilerinizi güncelleyin.";
					// Boş bir model döndür
					var emptyModel = new DersKayitViewModel
					{
						AkademikYil = DateTime.Now.Year,
						Donem = DateTime.Now.Month >= 9 ? 1 : 2,
						Sinif = "",
						Bolum = "",
						ZorunluDersler = new List<DersProgrami>(),
						SecmeliDersler = new List<DersProgrami>(),
						SeciliDersIds = new List<int>(),
						SecmeliZorunluAdet = 0,
						MevcutToplamKredi = 0,
						ToplamGerekenKredi = 30
					};
					return View(emptyModel);
				}

				var (defaultYil, defaultDonem) = await GetAktifDonemAsync();
			var hedefDonem = donem ?? defaultDonem;
			var hedefYil = akademikYil ?? defaultYil;

			// Ders kayıt zamanı kontrolü (sadece uyarı göster, sayfayı göstermeye devam et)
			var kayitZamaniAktif = await IsDersKayitZamaniAktif(hedefYil, hedefDonem);
			if (!kayitZamaniAktif)
			{
				ViewBag.KayitZamaniUyari = "Ders kayıt zamanı henüz açılmamış veya kapanmıştır. Ders seçimi yapamazsınız.";
			}

			// AGNO hesapla
			var agno = CalculateAGNO(user.Id);
			ViewBag.AGNO = agno;

			// Alttan dersleri getir (FF olan dersler) - Sadece hedef döneme ait olanlar
			// FF ders Güz döneminden ise sadece Güz'de, Bahar döneminden ise sadece Bahar'da alınabilir
			// ÖNEMLİ: FF dersin orijinal dönemi (ders programındaki Donem) ile aktif dönem (hedefDonem) eşleşmeli
			var tumAlttanDersler = await GetAlttanDersler(user.Id);
			var alttanDersProgramiIds = tumAlttanDersler.Select(k => k.DersProgramiId).Distinct().ToList();
			var alttanDersProgramlari = await _context.DersProgramlari
				.Where(d => alttanDersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var alttanDersMap = alttanDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// Sadece hedef döneme ait FF dersleri göster
			// FF dersin orijinal dönemi (ders programındaki Donem) ile hedef dönem (hedefDonem) eşleşmeli
			// Öğrenci hangi dönemdeyse, o dönemin FF'lerini görmeli
			var alttanDerslerDetay = tumAlttanDersler
				.Select(k => new
				{
					Kayit = k,
					Ders = alttanDersMap.ContainsKey(k.DersProgramiId) ? alttanDersMap[k.DersProgramiId] : null
				})
				.Where(x => x.Ders != null && x.Ders.Donem == hedefDonem) // Ders programındaki dönem ile hedef dönem eşleşmeli
				.ToList();

			ViewBag.AlttanDersler = alttanDerslerDetay;

			// Dönem tekrar kontrolü
			var donemTekrarGerekli = CheckDonemTekrar(user.Id);
			ViewBag.DonemTekrarGerekli = donemTekrarGerekli;

			if (donemTekrarGerekli)
			{
				TempData["Error"] = "Son iki dönem üst üste AGNO'nuz 2.0'ın altında kaldığı için dönem tekrarı yapmanız gerekmektedir.";
				return RedirectToAction("Index");
			}

			// Geçmiş dersleri getir (notları ile birlikte)
			var gecmisKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && (k.AkademikYil < hedefYil || (k.AkademikYil == hedefYil && k.Donem < hedefDonem)))
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ToListAsync();

			var gecmisDersProgramiIds = gecmisKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var gecmisDersProgramlari = await _context.DersProgramlari
				.Where(d => gecmisDersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var gecmisDersMap = gecmisDersProgramlari.ToDictionary(d => d.Id, d => d);

			var gecmisDersler = gecmisKayitlar
				.Select(k => new
				{
					DersAdi = gecmisDersMap.ContainsKey(k.DersProgramiId) ? gecmisDersMap[k.DersProgramiId].DersAdi : "Bilinmeyen Ders",
					AkademikYil = k.AkademikYil,
					Donem = k.Donem == 1 ? "Güz" : "Bahar",
					HarfNotu = k.HarfNotu ?? "-",
					Kredi = k.Kredi,
					IsAlttan = k.IsAlttan,
					IsUstten = k.IsUstten
				})
				.ToList();

			ViewBag.GecmisDersler = gecmisDersler;

			// Önce ders kredilerini güncelle (1. ve 2. sınıflar için 30 kredi olacak şekilde)
			await UpdateDersKredileriAsync(user.Sinif);

			// Kendi dönemine ait dersleri getir (önce veritabanından çek, sonra bellekte filtrele)
			var tumDerslerDb = await _context.DersProgramlari
				.Where(d => d.Bolum == user.Bolum && 
				           d.Sinif == user.Sinif && 
				           d.Donem == hedefDonem)
				.ToListAsync();

			// Eski dummy dersleri filtrele - bellekte
			var tumDersler = tumDerslerDb
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını filtrele
				.OrderByDescending(d => d.IsSecmeli)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Üstten ders alma kontrolü (MADDE 15/4: AGNO >= 2.50 ve alttan ders yoksa)
			// Alttan dersi olan hiç kimse üstten ders alamaz (sadece hedef dönem değil, tüm alttan dersler kontrol edilir)
			var hedefDonemAlttanDersler = tumAlttanDersler.Where(k => k.Donem == hedefDonem).ToList();
			var usttenDersAlabilir = agno >= 2.50 && !tumAlttanDersler.Any(); // Tüm alttan dersler kontrol edilir
			ViewBag.UsttenDersAlabilir = usttenDersAlabilir;

			// Üstten dersler (bir üst sınıfın dersleri)
			var usttenDersler = new List<DersProgrami>();
			var sinifNumarasi = ParseSinif(user.Sinif);
			if (usttenDersAlabilir)
			{
				if (sinifNumarasi < 4)
				{
					var ustSinif = $"{sinifNumarasi + 1}. Sınıf";
					// Önce veritabanından çek, sonra bellekte filtrele
					var usttenDerslerDb = await _context.DersProgramlari
						.Where(d => d.Bolum == user.Bolum && 
						           d.Sinif == ustSinif && 
						           d.Donem == hedefDonem)
						.ToListAsync();

					// Eski dummy dersleri filtrele - bellekte
					usttenDersler = usttenDerslerDb
						.Where(d => !d.DersAdi.StartsWith("Ders ") && 
						           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
						           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını filtrele
						.OrderBy(d => d.DersAdi)
						.ToList();
				}
			}
			ViewBag.UsttenDersler = usttenDersler;

			var ogretmenMap = new Dictionary<string, string>();
			foreach (var ders in tumDersler.Concat(usttenDersler))
			{
				if (!ogretmenMap.ContainsKey(ders.OgretmenId))
				{
					var ogretmen = await _userManager.FindByIdAsync(ders.OgretmenId);
					ogretmenMap[ders.OgretmenId] = ogretmen?.Email ?? "Bilinmiyor";
				}
			}
			ViewBag.Ogretmenler = ogretmenMap;

			var mevcutKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
				.ToListAsync();

			var seciliIds = mevcutKayitlar.Select(k => k.DersProgramiId).ToList();

			// Seçmeli dersler için mevcut kayıt sayılarını hesapla
			var secmeliDersler = tumDersler.Where(d => d.IsSecmeli).ToList();
			var secmeliKayitSayilari = new Dictionary<int, int>();
			foreach (var ders in secmeliDersler)
			{
				var kayitSayisi = await _context.OgrenciDersKayitlari
					.Where(k => k.DersProgramiId == ders.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
					.CountAsync();
				secmeliKayitSayilari[ders.Id] = kayitSayisi;
			}
			ViewBag.SecmeliKayitSayilari = secmeliKayitSayilari;

			// Müfredat panelindeki ders listesini al
			var mufredatDersleri = GetMufredatDersleri();
			
			// Zorunlu dersleri sadece müfredat panelindeki derslerden filtrele
			var zorunluDersler = tumDersler
				.Where(d => !d.IsSecmeli && 
				           mufredatDersleri.ContainsKey(user.Sinif) && 
				           mufredatDersleri[user.Sinif].Contains(d.DersAdi))
				.ToList();

			var viewModel = new DersKayitViewModel
			{
				AkademikYil = hedefYil,
				Donem = hedefDonem,
				Sinif = user.Sinif,
				Bolum = user.Bolum,
				ZorunluDersler = zorunluDersler,
				SecmeliDersler = secmeliDersler,
				SeciliDersIds = seciliIds,
				SecmeliZorunluAdet = sinifNumarasi >= 3 ? 3 : 0,
				MevcutToplamKredi = mevcutKayitlar.Sum(k => k.Kredi)
			};

			if (TempData["Success"] != null)
			{
				ViewBag.SuccessMessage = TempData["Success"]?.ToString();
			}

			if (TempData["Error"] != null)
			{
				ViewBag.ErrorMessage = TempData["Error"]?.ToString();
			}

			return View("DersAlma", viewModel);
			}
			catch (Exception ex)
			{
				// Hata durumunda loglama yapılabilir
				TempData["Error"] = $"Bir hata oluştu: {ex.Message}";
				return RedirectToAction("Index");
			}
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersAlmaSubmit(int donem, int akademikYil, List<int> selectedDersIds, List<int> selectedAlttanDersIds, List<int> selectedUsttenDersIds)
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Ders kayıt zamanı kontrolü
			var kayitZamaniAktif = await IsDersKayitZamaniAktif(akademikYil, donem);
			if (!kayitZamaniAktif)
			{
				TempData["Error"] = "Ders kayıt zamanı henüz açılmamış veya kapanmıştır. Ders seçimi yapamazsınız.";
				return RedirectToAction("DersAlma", new { donem = donem, akademikYil = akademikYil });
			}

			// Dönem tekrar kontrolü
			if (CheckDonemTekrar(user.Id))
			{
				TempData["Error"] = "Son iki dönem üst üste AGNO'nuz 2.0'ın altında kaldığı için dönem tekrarı yapmanız gerekmektedir.";
				return RedirectToAction("Index");
			}

			if (selectedDersIds == null)
			{
				selectedDersIds = new List<int>();
			}
			if (selectedAlttanDersIds == null)
			{
				selectedAlttanDersIds = new List<int>();
			}
			if (selectedUsttenDersIds == null)
			{
				selectedUsttenDersIds = new List<int>();
			}

			var hedefDonem = donem;
			var hedefYil = akademikYil;
			var sinifNumarasi = ParseSinif(user.Sinif);
			var zorunluSecmeliSayisi = sinifNumarasi >= 3 ? 3 : 0;

			// AGNO ve alttan ders kontrolü
			var agno = CalculateAGNO(user.Id);
			var tumAlttanDersler = await GetAlttanDersler(user.Id);
			
			// FF derslerin ders programı bilgilerini getir
			var alttanDersProgramiIds = tumAlttanDersler.Select(k => k.DersProgramiId).Distinct().ToList();
			var alttanDersProgramlari = await _context.DersProgramlari
				.Where(d => alttanDersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var alttanDersMap = alttanDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// Sadece hedef döneme ait FF dersleri kontrol et
			// FF dersin orijinal dönemi (ders programındaki Donem) ile aktif dönem (hedefDonem) eşleşmeli
			// Öğrenci hangi dönemdeyse, o dönemin FF'lerini görmeli
			var hedefDonemAlttanDersler = tumAlttanDersler
				.Where(k => alttanDersMap.ContainsKey(k.DersProgramiId) && 
				           alttanDersMap[k.DersProgramiId].Donem == hedefDonem)
				.ToList();

			// Alttan ders kontrolü: Eğer hedef döneme ait alttan ders varsa, önce onları almalı
			if (hedefDonemAlttanDersler.Any() && selectedAlttanDersIds.Count == 0)
			{
				var donemAd = hedefDonem == 1 ? "Güz" : "Bahar";
				TempData["Error"] = $"Bu dönem ({donemAd}) için alttan dersleriniz bulunmaktadır. Önce alttan derslerinizi seçmelisiniz.";
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}
			
			// Seçilen alttan derslerin dönem kontrolü
			if (selectedAlttanDersIds.Any())
			{
				var secilenAlttanDersler = await _context.DersProgramlari
					.Where(d => selectedAlttanDersIds.Contains(d.Id))
					.ToListAsync();
				
				// FF derslerin orijinal dönemlerini kontrol et (zaten yukarıda alttanDersMap var, onu kullan)
				foreach (var secilenAlttan in secilenAlttanDersler)
				{
					// Bu dersin FF olduğu kaydı bul
					var ffKayit = hedefDonemAlttanDersler
						.FirstOrDefault(k => alttanDersMap.ContainsKey(k.DersProgramiId) && 
						                   alttanDersMap[k.DersProgramiId].DersAdi == secilenAlttan.DersAdi);
					
					if (ffKayit != null && alttanDersMap.ContainsKey(ffKayit.DersProgramiId))
					{
						// FF dersin orijinal dönemi (ders programındaki Donem) ile seçilen dersin dönemi eşleşmeli
						var ffDersDonem = alttanDersMap[ffKayit.DersProgramiId].Donem;
						if (secilenAlttan.Donem != ffDersDonem)
						{
							var donemAd = ffDersDonem == 1 ? "Güz" : "Bahar";
							TempData["Error"] = $"{secilenAlttan.DersAdi} dersi {donemAd} döneminden FF aldığınız için sadece {donemAd} döneminde alınabilir.";
							return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
						}
					}
				}
			}

			// Üstten ders alma kontrolü (MADDE 15/4: AGNO >= 2.50 ve alttan ders yoksa)
			// Alttan dersi olan hiç kimse üstten ders alamaz (sadece hedef dönem değil, tüm alttan dersler kontrol edilir)
			var usttenDersAlabilir = agno >= 2.50 && !tumAlttanDersler.Any(); // Tüm alttan dersler kontrol edilir
			if (selectedUsttenDersIds.Any() && !usttenDersAlabilir)
			{
				if (tumAlttanDersler.Any())
				{
					TempData["Error"] = "Alttan dersiniz bulunduğu için üstten ders alamazsınız. Önce alttan derslerinizi tamamlamalısınız.";
				}
				else
				{
					TempData["Error"] = "Üstten ders alabilmek için AGNO'nuzun 2.50'nin üstünde olması gerekir.";
				}
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}

			// Seçilen dersleri getir
			var tumSecilenIds = selectedDersIds.Concat(selectedAlttanDersIds).Concat(selectedUsttenDersIds).Distinct().ToList();
			var secilenDersler = await _context.DersProgramlari
				.Where(d => tumSecilenIds.Contains(d.Id))
				.ToListAsync();

			// Zorunlu dersler artık otomatik seçilmiyor - öğrenci manuel olarak seçecek
			// Zorunlu derslerin seçilip seçilmediğini kontrol et
			var mufredatDersleri = GetMufredatDersleri();
			var zorunluDersler = await _context.DersProgramlari
				.Where(d => d.Bolum == user.Bolum && 
				           d.Sinif == user.Sinif && 
				           d.Donem == hedefDonem &&
				           !d.IsSecmeli &&
				           mufredatDersleri.ContainsKey(user.Sinif) && 
				           mufredatDersleri[user.Sinif].Contains(d.DersAdi))
				.ToListAsync();

			// Eski dummy dersleri filtrele
			zorunluDersler = zorunluDersler
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
				.ToList();

			var secilenZorunluDersler = secilenDersler.Where(d => zorunluDersler.Any(z => z.Id == d.Id)).ToList();
			if (secilenZorunluDersler.Count != zorunluDersler.Count)
			{
				var secilmeyenZorunluDersler = zorunluDersler.Where(z => !secilenDersler.Any(s => s.Id == z.Id)).Select(z => z.DersAdi).ToList();
				TempData["Error"] = $"Tüm zorunlu dersleri seçmelisiniz. Seçilmeyen zorunlu dersler: {string.Join(", ", secilmeyenZorunluDersler)}";
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}

			var toplamKredi = secilenDersler.Sum(d => d.Kredi);

			// MADDE 15/1: AGNO < 2.50 ise max 40 Kredi, AGNO >= 2.50 ise max 45 Kredi
			if (usttenDersAlabilir)
			{
				// AGNO >= 2.50: Max 45 Kredi
				if (toplamKredi > 45)
				{
					TempData["Error"] = $"AGNO'nuz 2.50 ve üzeri olduğu için üstten ders alabilirsiniz, ancak toplam kredi 45'i geçemez. Şu an: {toplamKredi}.";
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}
			else
			{
				// AGNO < 2.50: Max 40 Kredi
				if (toplamKredi > 40)
				{
					TempData["Error"] = $"AGNO'nuz 2.50'nin altında olduğu için toplam kredi 40'ı geçemez. Şu an: {toplamKredi}.";
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}

			// Normal dönem için 30 kredi kontrolü (üstten ders yoksa)
			if (!selectedUsttenDersIds.Any() && toplamKredi != 30)
			{
				TempData["Error"] = $"Seçilen derslerin toplam kredisi 30 olmalıdır. Şu an: {toplamKredi}.";
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}

			var secmeliAdet = secilenDersler.Count(d => d.IsSecmeli && selectedDersIds.Contains(d.Id));
			if (zorunluSecmeliSayisi > 0 && secmeliAdet != zorunluSecmeliSayisi)
			{
				TempData["Error"] = $"3. ve 4. sınıf öğrencileri dönemde tam {zorunluSecmeliSayisi} seçmeli ders seçmelidir. Şu an: {secmeliAdet}.";
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}

			var mevcutKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
				.ToListAsync();

			var mevcutIdSet = mevcutKayitlar.Select(k => k.DersProgramiId).ToHashSet();

			// Kontenjan kontrolü SADECE seçmeli dersler için yapılır
			var doluSecmeliDersler = new List<string>();
			foreach (var ders in secilenDersler.Where(d => d.IsSecmeli))
			{
				var mevcutSayisi = await _context.OgrenciDersKayitlari
					.Where(k => k.DersProgramiId == ders.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
					.CountAsync();

				if (mevcutIdSet.Contains(ders.Id))
				{
					mevcutSayisi -= 1; // öğrenci kendi kaydını yeniliyor
				}

				if (mevcutSayisi >= ders.Kontenjan)
				{
					doluSecmeliDersler.Add(ders.DersAdi);
				}
			}

			if (doluSecmeliDersler.Any())
			{
				var dersListesi = string.Join(", ", doluSecmeliDersler);
				TempData["Error"] = $"Seçtiğiniz seçmeli ders(ler) için kontenjan dolmuştur: {dersListesi}. Lütfen başka seçmeli ders(ler) seçiniz.";
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}

			_context.OgrenciDersKayitlari.RemoveRange(mevcutKayitlar);

			// Alttan dersleri ekle
			foreach (var dersId in selectedAlttanDersIds)
			{
				var ders = secilenDersler.FirstOrDefault(d => d.Id == dersId);
				if (ders != null)
				{
					var kayit = new OgrenciDersKaydi
					{
						StudentId = user.Id,
						DersProgramiId = ders.Id,
						AkademikYil = hedefYil,
						Donem = hedefDonem,
						IsSecmeli = ders.IsSecmeli,
						IsUstten = false,
						IsAlttan = true,
						Kredi = ders.Kredi,
						Durum = "Devam"
					};
					_context.OgrenciDersKayitlari.Add(kayit);
				}
			}

			// Üstten dersleri ekle
			foreach (var dersId in selectedUsttenDersIds)
			{
				var ders = secilenDersler.FirstOrDefault(d => d.Id == dersId);
				if (ders != null)
				{
					var kayit = new OgrenciDersKaydi
					{
						StudentId = user.Id,
						DersProgramiId = ders.Id,
						AkademikYil = hedefYil,
						Donem = hedefDonem,
						IsSecmeli = ders.IsSecmeli,
						IsUstten = true,
						IsAlttan = false,
						Kredi = ders.Kredi,
						Durum = "Devam"
					};
					_context.OgrenciDersKayitlari.Add(kayit);
				}
			}

			// Normal dönem derslerini ekle
			foreach (var dersId in selectedDersIds)
			{
				if (!selectedAlttanDersIds.Contains(dersId) && !selectedUsttenDersIds.Contains(dersId))
				{
					var ders = secilenDersler.FirstOrDefault(d => d.Id == dersId);
					if (ders != null)
					{
						var kayit = new OgrenciDersKaydi
						{
							StudentId = user.Id,
							DersProgramiId = ders.Id,
							AkademikYil = hedefYil,
							Donem = hedefDonem,
							IsSecmeli = ders.IsSecmeli,
							IsUstten = false,
							IsAlttan = false,
							Kredi = ders.Kredi,
							Durum = "Devam"
						};
						_context.OgrenciDersKayitlari.Add(kayit);
					}
				}
			}

			await _context.SaveChangesAsync();

			TempData["Success"] = "Ders seçimleriniz başarıyla kaydedildi.";
			return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
		}

		private static int ParseSinif(string? sinif)
		{
			if (string.IsNullOrWhiteSpace(sinif))
			{
				return 0;
			}

			var digits = new string(sinif.Where(char.IsDigit).ToArray());
			return int.TryParse(digits, out var value) ? value : 0;
		}

		public async Task<IActionResult> Transkript()
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Tüm ders kayıtlarını getir
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ToListAsync();

			// Ders programı bilgilerini getir
			var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Dönemlere göre grupla
			var donemGruplari = tumKayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.GroupBy(k => new { k.AkademikYil, k.Donem })
				.OrderByDescending(g => g.Key.AkademikYil)
				.ThenByDescending(g => g.Key.Donem)
				.ToList();

			// Genel AGNO hesapla
			var genelAGNO = CalculateAGNO(user.Id);
			
			// Dönem bazında AGNO hesapla
			var donemAGNOLari = CalculateDonemBazindaAGNO(user.Id);

			ViewBag.TumKayitlar = tumKayitlar;
			ViewBag.DersMap = dersMap;
			ViewBag.DonemGruplari = donemGruplari;
			ViewBag.GenelAGNO = genelAGNO;
			ViewBag.DonemAGNOLari = donemAGNOLari;
			ViewBag.User = user;

			return View();
		}

		// Aktif dönemi getiren helper method
		protected async Task<(int AkademikYil, int Donem)> GetAktifDonemAsync()
		{
			var aktifDonem = await _context.AktifDonemler
				.Where(a => a.Aktif)
				.OrderByDescending(a => a.OlusturmaTarihi)
				.FirstOrDefaultAsync();

			if (aktifDonem != null)
			{
				return (aktifDonem.AkademikYil, aktifDonem.Donem);
			}

			// Eğer aktif dönem yoksa, otomatik olarak mevcut dönemi hesapla
			return GetCurrentAkademikDonem();
		}

		// Otomatik dönem hesaplama (fallback)
		private static (int AkademikYil, int Donem) GetCurrentAkademikDonem()
		{
			var now = DateTime.UtcNow;
			if (now.Month >= 2 && now.Month <= 7)
			{
				return (now.Year, 2); // Bahar
			}

			return (now.Month >= 8 ? now.Year : now.Year - 1, 1); // Güz
		}

		// Dönem bazında AGNO hesaplama
		private Dictionary<(int AkademikYil, int Donem), double> CalculateDonemBazindaAGNO(string studentId)
		{
			var tumKayitlar = _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
				.ToList();

			if (!tumKayitlar.Any())
			{
				return new Dictionary<(int, int), double>();
			}

			var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToList();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Dönemlere göre grupla
			var donemGruplari = tumKayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.GroupBy(k => new { k.AkademikYil, k.Donem })
				.ToList();

			var donemAGNOLari = new Dictionary<(int, int), double>();

			foreach (var donemGrup in donemGruplari)
			{
				var donemKayitlari = donemGrup.ToList();

				// Aynı ders için tekrar alınanları filtrele (en son not geçerli)
				var dersAdiGruplari = donemKayitlari
					.GroupBy(k => dersMap[k.DersProgramiId].DersAdi)
					.ToList();

				var sonKayitlar = dersAdiGruplari
					.Select(g => g.OrderByDescending(k => k.KayitTarihi).First())
					.ToList();

				double toplamPuan = 0.0;
				int toplamKredi = 0;

				foreach (var kayit in sonKayitlar)
				{
					var harfNotuPuan = HarfNotuToPuan(kayit.HarfNotu);
					if (harfNotuPuan.HasValue)
					{
						toplamPuan += harfNotuPuan.Value * kayit.Kredi;
						toplamKredi += kayit.Kredi;
					}
				}

				var donemAGNO = toplamKredi > 0 ? Math.Round(toplamPuan / toplamKredi, 2, MidpointRounding.AwayFromZero) : 0.0;
				donemAGNOLari[(donemGrup.Key.AkademikYil, donemGrup.Key.Donem)] = donemAGNO;
			}

			return donemAGNOLari;
		}

		// AGNO (Ağırlıklı Genel Not Ortalaması) hesaplama - Yönetmelik MADDE 28'e göre
		// AGNO = (Her dersin Kredi × Harf notu katsayısı) toplamı / Toplam Kredi
		// Virgülden sonra iki hane olacak şekilde yuvarlatılır
		// Tekrar alınan dersler için en son not geçerlidir (MADDE 15/6)
		private double CalculateAGNO(string studentId)
		{
			// Tüm kayıtları getir (harf notu olanlar)
			var tumKayitlar = _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
				.ToList();

			if (!tumKayitlar.Any())
			{
				return 0.0;
			}

			// Ders programı bilgilerini getir
			var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToList();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Aynı ders için tekrar alınanları bul - en son not geçerli (MADDE 15/6)
			// Ders adına göre grupla ve en son akademik yıl/dönem olanı al
			var dersAdiGruplari = tumKayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.GroupBy(k => dersMap[k.DersProgramiId].DersAdi)
				.ToList();

			var sonKayitlar = new List<OgrenciDersKaydi>();

			foreach (var grup in dersAdiGruplari)
			{
				// En son alınan dersi bul (akademik yıl ve dönem en yüksek olan)
				var enSonKayit = grup
					.OrderByDescending(k => k.AkademikYil)
					.ThenByDescending(k => k.Donem)
					.ThenByDescending(k => k.KayitTarihi)
					.First();

				sonKayitlar.Add(enSonKayit);
			}

			// AGNO hesapla: (Kredi × Harf notu katsayısı) toplamı / Toplam Kredi (MADDE 28 - Kredi ile)
			double toplamPuan = 0.0;
			int toplamKredi = 0;

			foreach (var kayit in sonKayitlar)
			{
				var harfNotuPuan = HarfNotuToPuan(kayit.HarfNotu);
				if (harfNotuPuan.HasValue)
				{
					toplamPuan += harfNotuPuan.Value * kayit.Kredi;
					toplamKredi += kayit.Kredi;
				}
			}

			if (toplamKredi == 0)
			{
				return 0.0;
			}

			var agno = toplamPuan / toplamKredi;
			// Virgülden sonra iki hane olacak şekilde yuvarlat (MADDE 28)
			return Math.Round(agno, 2, MidpointRounding.AwayFromZero);
		}

		// Harf notunu sayısal puana çevir
		private static double? HarfNotuToPuan(string? harfNotu)
		{
			if (string.IsNullOrWhiteSpace(harfNotu))
			{
				return null;
			}

			return harfNotu.ToUpper() switch
			{
				"AA" => 4.0,
				"BA" => 3.5,
				"BB" => 3.0,
				"CB" => 2.5,
				"CC" => 2.0,
				"DC" => 1.5,
				"DD" => 1.0,
				"FF" => 0.0,
				_ => null
			};
		}

		// Alttan dersleri getir (FF olan dersler)
		private async Task<List<OgrenciDersKaydi>> GetAlttanDersler(string studentId)
		{
			return await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && k.HarfNotu == "FF")
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ToListAsync();
		}

		// Son 2 dönemin AGNO'sunu kontrol et (MADDE 29: Başarısızlık durumu)
		// En son AGNO ve bir önceki AGNO < 2.00 ise başarısız duruma düşer
		private bool CheckDonemTekrar(string studentId)
		{
			// Tüm dönemlerin AGNO'sunu hesapla
			var tumKayitlar = _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
				.ToList();

			if (tumKayitlar.Count < 2)
			{
				return false;
			}

			// Ders programı bilgilerini getir
			var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToList();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Dönemlere göre grupla
			var donemGruplari = tumKayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.GroupBy(k => new { k.AkademikYil, k.Donem })
				.OrderByDescending(g => g.Key.AkademikYil)
				.ThenByDescending(g => g.Key.Donem)
				.ToList();

			if (donemGruplari.Count < 2)
			{
				return false;
			}

			// Son 2 dönemin AGNO'sunu hesapla
			var sonIkiDonemAGNO = new List<double>();

			for (int i = 0; i < Math.Min(2, donemGruplari.Count); i++)
			{
				var donem = donemGruplari[i];
				var donemKayitlari = donem.ToList();

				// Aynı ders için tekrar alınanları filtrele (en son not geçerli)
				var dersAdiGruplari = donemKayitlari
					.GroupBy(k => dersMap[k.DersProgramiId].DersAdi)
					.ToList();

				var sonKayitlar = dersAdiGruplari
					.Select(g => g.OrderByDescending(k => k.KayitTarihi).First())
					.ToList();

				double toplamPuan = 0.0;
				int toplamKredi = 0;

				foreach (var kayit in sonKayitlar)
				{
					var harfNotuPuan = HarfNotuToPuan(kayit.HarfNotu);
					if (harfNotuPuan.HasValue)
					{
						toplamPuan += harfNotuPuan.Value * kayit.Kredi;
						toplamKredi += kayit.Kredi;
					}
				}

				var donemAGNO = toplamKredi > 0 ? Math.Round(toplamPuan / toplamKredi, 2, MidpointRounding.AwayFromZero) : 0.0;
				sonIkiDonemAGNO.Add(donemAGNO);
			}

			// MADDE 29: En son AGNO ve bir önceki AGNO < 2.00 ise başarısız
			if (sonIkiDonemAGNO.Count == 2)
			{
				return sonIkiDonemAGNO[0] < 2.00 && sonIkiDonemAGNO[1] < 2.00;
			}

			return false;
		}

		// Ders kayıt zamanı kontrolü
		// Admin ders kayıt zamanını aktif ettiğinde (Aktif = true), tüm öğrenciler ders seçebilir
		private async Task<bool> IsDersKayitZamaniAktif(int akademikYil, int donem)
		{
			var kayitZamani = await _context.DersKayitZamanlari
				.FirstOrDefaultAsync(d => d.AkademikYil == akademikYil && d.Donem == donem && d.Aktif);

			// Admin aktif ettiyse (Aktif = true), direkt true döndür
			// Sorgu zaten Aktif = true ile çekildiği için, kayitZamani null değilse aktif demektir
			return kayitZamani != null;
		}

		// Müfredat panelindeki ders listesini döndüren helper method
		private Dictionary<string, HashSet<string>> GetMufredatDersleri()
		{
			var mufredat = new Dictionary<string, List<string>>
			{
				["1. Sınıf"] = new List<string>
				{
					"Matematik I", "Fizik I", "Bilgisayar Bilimlerine Giriş", "Programlamaya Giriş",
					"Türk Dili I", "İngilizce I", "Atatürk İlkeleri ve İnkılap Tarihi I", "Temel Elektronik"
				},
				["2. Sınıf"] = new List<string>
				{
					"Matematik II", "Fizik II", "Veri Yapıları", "Nesne Yönelimli Programlama",
					"Algoritmalar", "Lineer Cebir", "Türk Dili II", "İngilizce II"
				},
				["3. Sınıf"] = new List<string>
				{
					"Veritabanı Sistemleri", "İşletim Sistemleri", "Bilgisayar Ağları", "Yazılım Mühendisliği",
					"Staj I", "Olasılık ve İstatistik",
					"Web Programlama", "Mobil Programlama", "Bilgisayar Grafikleri",
					"Yapay Zeka Temelleri", "Veri Madenciliği", "İnsan Bilgisayar Etkileşimi"
				},
				["4. Sınıf"] = new List<string>
				{
					"Bitirme Projesi", "Yapay Zeka", "Makine Öğrenmesi", "Staj II", "Yazılım Proje Yönetimi",
					"Bilgi Güvenliği", "Dağıtık Sistemler", "Seçmeli I", "Seçmeli II", "Seçmeli III", "Seçmeli IV"
				}
			};

			// HashSet'e çevir (daha hızlı lookup için)
			return mufredat.ToDictionary(
				kvp => kvp.Key,
				kvp => new HashSet<string>(kvp.Value, StringComparer.OrdinalIgnoreCase)
			);
		}

		// Dummy dersleri filtrele (merkezi method)
		private bool IsDummyDers(string dersAdi)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return false;

			return dersAdi.StartsWith("Ders ") ||
			       (dersAdi.Length <= 5 && Regex.IsMatch(dersAdi, @"^\d+\.\d+$")) ||
			       Regex.IsMatch(dersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase);
		}

		// Ders kredilerini güncelle (1. ve 2. sınıflar için 30 kredi olacak şekilde)
		private async Task UpdateDersKredileriAsync(string sinif)
		{
			var krediMap = new Dictionary<string, Dictionary<string, int>>
			{
				["1. Sınıf"] = new Dictionary<string, int>
				{
					["Matematik I"] = 6,
					["Fizik I"] = 5,
					["Bilgisayar Bilimlerine Giriş"] = 4,
					["Programlamaya Giriş"] = 5,
					["İngilizce I"] = 2,
					["Türk Dili I"] = 2,
					["Atatürk İlkeleri ve İnkılap Tarihi I"] = 2,
					["Temel Elektronik"] = 4
				},
				["2. Sınıf"] = new Dictionary<string, int>
				{
					["Matematik II"] = 6,
					["Fizik II"] = 5,
					["Veri Yapıları"] = 5,
					["Nesne Yönelimli Programlama"] = 4,
					["Algoritmalar"] = 3,
					["İngilizce II"] = 2,
					["Türk Dili II"] = 2,
					["Lineer Cebir"] = 3
				}
			};

			if (!krediMap.ContainsKey(sinif))
			{
				return;
			}

			var dersMap = krediMap[sinif];
			var dersler = await _context.DersProgramlari
				.Where(d => d.Sinif == sinif)
				.ToListAsync();

			var updated = false;
			var dersKrediMap = new Dictionary<int, int>(); // DersProgramiId -> YeniKredi

			foreach (var ders in dersler)
			{
				if (dersMap.TryGetValue(ders.DersAdi, out var defaultKredi) &&
					ders.Kredi != defaultKredi)
				{
					dersKrediMap[ders.Id] = defaultKredi;
					ders.Kredi = defaultKredi;
					updated = true;
				}
			}

			if (updated)
			{
				await _context.SaveChangesAsync();

				// Öğrenci kayıtlarındaki kredileri de güncelle
				if (dersKrediMap.Any())
				{
					var kayitlar = await _context.OgrenciDersKayitlari
						.Where(k => dersKrediMap.Keys.Contains(k.DersProgramiId))
						.ToListAsync();

					foreach (var kayit in kayitlar)
					{
						if (dersKrediMap.TryGetValue(kayit.DersProgramiId, out var yeniKredi))
						{
							kayit.Kredi = yeniKredi;
						}
					}

					if (kayitlar.Any())
					{
						await _context.SaveChangesAsync();
					}
				}
			}
		}
	}
}


