using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Obs.Models;
using Obs.Data;
using Obs.Services;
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
		private readonly SistemTarihiService _sistemTarihiService;

		public OgrenciController(UserManager<ApplicationUser> userManager, ApplicationDbContext context, SistemTarihiService sistemTarihiService)
		{
			_userManager = userManager;
			_context = context;
			_sistemTarihiService = sistemTarihiService;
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

				// Ad ve Soyad'ı veritabanından al (ApplicationUser'dan)
				var ad = user.Ad ?? "Tanımlı Değil";
				var soyad = user.Soyad ?? "Tanımlı Değil";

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

			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await GetAktifDonemAsync();

			// Öğrencinin kayıt olduğu dersleri getir
			// ÖNEMLİ: Sadece aktif döneme ait dersleri göster
			// ÖNEMLİ: Donem değeri 1 (Güz) veya 2 (Bahar) olmalı, yanlış değerleri filtrele
			var kayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           k.AkademikYil == aktifYil &&
				           k.Donem == aktifDonem && // Sadece aktif döneme ait dersler
				           (k.Donem == 1 || k.Donem == 2))
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ThenBy(k => k.DersProgramiId)
				.ToListAsync();

			// Ders programı bilgilerini getir
			// ÖNEMLİ: Sadece aktif döneme ait ders programlarını al
			var dersProgramiIds = kayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id) && d.Donem == aktifDonem) // Sadece aktif döneme ait dersler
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

			// Öğrenci bazında gruplama yap - aynı ders adına sahip birden fazla kayıt varsa, tek bir kayıt seç
			// Öncelik: 1) Not girilmiş kayıt (HarfNotu dolu), 2) En son kayıt tarihi, 3) En yüksek ID
			// ÖNEMLİ: Sadece aktif döneme ait dersleri göster
			var gruplanmisKayitlar = kayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId) &&
				           dersMap[k.DersProgramiId].Donem == aktifDonem && // Ders programı dönemi aktif dönemle eşleşmeli
				           IsDersDonemeUygun(dersMap[k.DersProgramiId].DersAdi, aktifDonem)) // Ders adına göre dönem kontrolü
				.GroupBy(k => new { 
					DersAdi = dersMap[k.DersProgramiId].DersAdi, 
					AkademikYil = k.AkademikYil, 
					Donem = k.Donem
				})
				.Select(g => g
					.OrderByDescending(k => !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-") // Önce harf notu girilmiş kayıtlar
					.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
					.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
					.First())
				.ToList();

			// Öğrencinin sınıfını kontrol et (Temel Elektronik filtresi için)
			var ogrenciSinifi = user.Sinif ?? "";
			var sinifNumarasi = 0;
			if (!string.IsNullOrEmpty(ogrenciSinifi))
			{
				var sinifMatch = Regex.Match(ogrenciSinifi, @"(\d+)");
				if (sinifMatch.Success)
				{
					int.TryParse(sinifMatch.Groups[1].Value, out sinifNumarasi);
				}
			}

			// Ders bilgilerini hazırla (eski dummy dersleri filtrele)
			// ÖNEMLİ: Ders adına göre dönem kontrolü yap (Fizik I -> Güz, Fizik II -> Bahar)
			var derslerim = gruplanmisKayitlar
				.Select(k => new
				{
					DersAdi = dersMap[k.DersProgramiId].DersAdi,
					DersDonem = dersMap[k.DersProgramiId].Donem,
					Kredi = dersMap[k.DersProgramiId].Kredi,
					OgretmenEmail = ogretmenDict.ContainsKey(dersMap[k.DersProgramiId].OgretmenId) 
						? ogretmenDict[dersMap[k.DersProgramiId].OgretmenId].Email 
						: "Bilinmiyor",
					AkademikYil = k.AkademikYil,
					Donem = k.Donem,
					IsSecmeli = k.IsSecmeli,
					HarfNotu = k.HarfNotu ?? "-" // Harf notunu ekle
				})
				.ToList() // Önce belleğe çek (Regex için)
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
				           (d.Donem == 1 || d.Donem == 2) &&
				           // Temel Elektronik dersini hiçbir öğrencide gösterme
				           !d.DersAdi.Equals("Temel Elektronik", StringComparison.OrdinalIgnoreCase) &&
				           // Sadece aktif döneme ait dersleri göster
				           d.AkademikYil == aktifYil &&
				           d.Donem == aktifDonem &&
				           d.DersDonem == aktifDonem &&
				           // Ders adına göre dönem kontrolü - Fizik I sadece Güz'de, Fizik II sadece Bahar'da gösterilmeli
				           IsDersDonemeUygun(d.DersAdi, aktifDonem))
				.Select(d => new
				{
					d.DersAdi,
					d.Kredi,
					d.OgretmenEmail,
					d.AkademikYil,
					d.Donem,
					DonemAd = d.Donem == 1 ? "Güz" : "Bahar",
					d.IsSecmeli,
					d.HarfNotu
				})
				.OrderByDescending(d => d.AkademikYil)
				.ThenByDescending(d => d.Donem)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Aynı ders adı + dönem kombinasyonu için sadece birini al (zaten gruplama yapıldı ama yine de kontrol)
			// ÖNEMLİ: Sadece aktif döneme ait dersleri göster
			var derslerimFiltreli = derslerim
				.Where(d => d.AkademikYil == aktifYil && d.Donem == aktifDonem) // Sadece aktif döneme ait dersler
				.GroupBy(d => new { d.AkademikYil, d.Donem, d.DersAdi })
				.Select(g => g.OrderByDescending(d => d.HarfNotu != "-").First()) // Harf notu olanı öncelikli
				.ToList();

			// Dersleri akademik yıl ve döneme göre grupla
			// ÖNEMLİ: Her dönem sadece kendi derslerini içermeli
			// Güz dönemi (Donem = 1) sadece Güz derslerini, Bahar dönemi (Donem = 2) sadece Bahar derslerini göstermeli
			// ÖNEMLİ: Donem değeri 1 veya 2 olmalı, geçersiz değerleri filtrele
			// ÖNEMLİ: derslerimFiltreli zaten geçerli dönem değerlerini içeriyor (1 veya 2)
			// Ama yine de bir kez daha kontrol edelim
			// ÖNEMLİ: Sadece aktif döneme ait dersleri göster
			var derslerGrup = derslerimFiltreli
				.Where(d => d.Donem == 1 || d.Donem == 2) // Sadece geçerli dönem değerleri (ekstra güvenlik)
				.Where(d => d.AkademikYil == aktifYil && d.Donem == aktifDonem) // Sadece aktif döneme ait dersler
				.GroupBy(d => new { d.AkademikYil, d.Donem, d.DonemAd })
				.OrderByDescending(g => g.Key.AkademikYil)
				.ThenByDescending(g => g.Key.Donem)
				.Select(g => new
				{
					AkademikYil = g.Key.AkademikYil,
					Donem = g.Key.Donem,
					DonemAd = g.Key.DonemAd,
					Dersler = g.ToList(), // GroupBy zaten dönem bazında grupladığı için tüm dersler ilgili döneme ait
					ToplamKredi = g.Sum(d => d.Kredi) // Sadece bu gruptaki derslerin kredilerini topla
				})
				.ToList();

			// Toplam kredi hesapla (filtrelenmiş listeden)
			var toplamKredi = derslerimFiltreli.Sum(d => d.Kredi);

			ViewBag.Derslerim = derslerimFiltreli;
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

			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await GetAktifDonemAsync();

			// Öğrencinin sadece aktif dönemdeki ders kayıtlarını getir (vize, final ve harf notu ile birlikte)
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonem)
				.OrderBy(k => k.DersProgramiId)
				.ToListAsync();

			// Ders programı bilgilerini de getir
			// ÖNEMLİ: Sadece aktif döneme ait ders programlarını al
			var tumDersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => tumDersProgramiIds.Contains(d.Id) && d.Donem == aktifDonem) // Sadece aktif döneme ait dersler
				.ToListAsync();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Öğrenci bazında gruplama yap - aynı ders adına sahip birden fazla kayıt varsa, tek bir kayıt seç
			// Öncelik: 1) Öğretmenin not girdiği kayıt (VizeNot veya FinalNot dolu), 2) En son kayıt tarihi, 3) En yüksek ID
			var kayitlar = tumKayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.GroupBy(k => dersMap[k.DersProgramiId].DersAdi) // Ders adına göre grupla
				.Select(g => g
					.OrderByDescending(k => (k.VizeNot.HasValue || k.FinalNot.HasValue) ? 1 : 0) // Önce not girilmiş kayıtlar
					.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
					.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
					.First())
				.ToList();

			// Gruplama sonrası ders programı ID'lerini güncelle
			var dersProgramiIds = kayitlar.Select(k => k.DersProgramiId).Distinct().ToList();

			// Her ders için vize ve final ortalamalarını hesapla (TÜM SINIFIN ORTALAMASI)
			var dersOrtalamalari = new Dictionary<int, (double? VizeOrtalama, double? FinalOrtalama, int VizeSayisi, int FinalSayisi)>();
			
			foreach (var dersProgramiId in dersProgramiIds)
			{
				// Tüm sınıfın bu ders için kayıtlarını getir (aktif dönem)
				var tumSinifKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => k.DersProgramiId == dersProgramiId && 
					           k.AkademikYil == aktifYil && 
					           k.Donem == aktifDonem)
					.ToListAsync();
				
				var vizeNotlar = tumSinifKayitlari.Where(k => k.VizeNot.HasValue).Select(k => k.VizeNot!.Value).ToList();
				var finalNotlar = tumSinifKayitlari.Where(k => k.FinalNot.HasValue).Select(k => k.FinalNot!.Value).ToList();
				
				var vizeOrtalama = vizeNotlar.Any() ? vizeNotlar.Average() : (double?)null;
				var finalOrtalama = finalNotlar.Any() ? finalNotlar.Average() : (double?)null;
				
				dersOrtalamalari[dersProgramiId] = (vizeOrtalama, finalOrtalama, vizeNotlar.Count, finalNotlar.Count);
			}

			// Öğrencinin sınıfını kontrol et (1. sınıf kontrolü için)
			var ogrenciSinifi = user.Sinif ?? "";
			var sinifNumarasi = 0;
			if (!string.IsNullOrEmpty(ogrenciSinifi))
			{
				var sinifMatch = Regex.Match(ogrenciSinifi, @"(\d+)");
				if (sinifMatch.Success)
				{
					int.TryParse(sinifMatch.Groups[1].Value, out sinifNumarasi);
				}
			}

			// ViewModel oluştur ve ders adına göre sırala (eski dummy dersleri filtrele)
			// ÖNEMLİ: Ders adına göre dönem kontrolü yap (Fizik I -> Güz, Fizik II -> Bahar)
			var notlar = kayitlar
				.Select(k => new
				{
					DersAdi = dersMap.ContainsKey(k.DersProgramiId) ? dersMap[k.DersProgramiId].DersAdi : "Bilinmeyen Ders",
					DersProgramiId = k.DersProgramiId,
					DersDonem = dersMap.ContainsKey(k.DersProgramiId) ? dersMap[k.DersProgramiId].Donem : 0,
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
				           !Regex.IsMatch(n.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) && // "1. Sınıf Ders 1-1" formatını filtrele
				           // Temel Elektronik dersini 1. sınıf 1. dönem için filtrele
				           !(n.DersAdi.Equals("Temel Elektronik", StringComparison.OrdinalIgnoreCase) && sinifNumarasi == 1 && aktifDonem == 1) &&
				           // Ders programı dönemi aktif dönemle eşleşmeli
				           n.DersDonem == aktifDonem &&
				           // Ders adına göre dönem kontrolü - Fizik I sadece Güz'de, Fizik II sadece Bahar'da gösterilmeli
				           IsDersDonemeUygun(n.DersAdi, aktifDonem))
				.Select(n => new
				{
					DersAdi = n.DersAdi,
					DersProgramiId = n.DersProgramiId,
					AkademikYil = n.AkademikYil,
					Donem = n.Donem,
					VizeNot = n.VizeNot,
					FinalNot = n.FinalNot,
					HamNot = n.HamNot,
					HarfNotu = n.HarfNotu,
					Kredi = n.Kredi,
					IsSecmeli = n.IsSecmeli,
					Durum = n.Durum
				})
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

			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();

			// Öğrencinin aktif dönemdeki ders kayıtlarını getir
			var ogrenciDersKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonem)
				.ToListAsync();

			// Eğer öğrencinin hiç ders kaydı yoksa, ders programı gözükmesin
			if (!ogrenciDersKayitlari.Any())
			{
				ViewBag.DersProgramlari = new List<DersProgrami>();
				ViewBag.OgretmenDict = new Dictionary<string, string>();
				ViewBag.Bolum = user.Bolum;
				ViewBag.Sinif = user.Sinif;
				ViewBag.AktifYil = aktifYil;
				ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
				ViewBag.DersKaydiYok = true;
				return View();
			}

			// Öğrencinin kayıt olduğu ders programı ID'lerini al
			var dersProgramiIds = ogrenciDersKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();

			// Sadece öğrencinin kayıt olduğu derslerin programlarını getir
			// Ve sadece gün ve saat bilgisi olan (programlanmış) dersleri göster
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id) &&
				           !string.IsNullOrEmpty(d.Gun) && 
				           !string.IsNullOrEmpty(d.Saat))
				.OrderBy(d => d.Gun)
				.ThenBy(d => d.Saat)
				.ToListAsync();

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
			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
			ViewBag.DersKaydiYok = false;

			return View();
		}


		public async Task<IActionResult> SinavTakvimi()
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();

			// Öğrencinin kayıtlı olduğu dersleri getir (aktif dönem)
			var ogrenciKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonem)
				.ToListAsync();

			var dersProgramiIds = ogrenciKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();

			// ÖNEMLİ: Sınav tarihlerini ders adına göre bul (ID'ye güvenme)
			// Çünkü admin aynı ders için farklı ID'lere sahip kayıtlara sınav tarihi eklemiş olabilir
			var ogrenciDersAdlari = dersProgramlari.Select(d => d.DersAdi).Distinct().ToList();
			var ogrenciDersSiniflari = dersProgramlari.Select(d => d.Sinif).Distinct().ToList();
			
			// Öğrencinin aldığı her ders adı için, o ders adına sahip tüm ders programı ID'lerini bul
			var dersAdiToIdsMap = new Dictionary<string, List<int>>();
			var tumIlgiliDersProgramiIds = new List<int>();
			
			foreach (var dersAdi in ogrenciDersAdlari)
			{
				// ÖNEMLİ: Sadece aktif döneme ait ders programlarını al
				var buDersAdinaSahipIds = await _context.DersProgramlari
					.Where(d => d.DersAdi == dersAdi && 
					           ogrenciDersSiniflari.Contains(d.Sinif) &&
					           d.Bolum == user.Bolum &&
					           d.Donem == aktifDonem) // Sadece aktif döneme ait dersler
					.Select(d => d.Id)
					.ToListAsync();
				dersAdiToIdsMap[dersAdi] = buDersAdinaSahipIds;
				tumIlgiliDersProgramiIds.AddRange(buDersAdinaSahipIds);
			}
			
			// Tüm ilgili ders programı ID'lerini distinct yap
			tumIlgiliDersProgramiIds = tumIlgiliDersProgramiIds.Distinct().ToList();

			// Bu dersler için sınav tarihlerini getir (tüm ilgili ID'ler için)
			// ÖNEMLİ: Sadece aktif döneme ait ders programlarına ait sınav tarihlerini al
			// tumIlgiliDersProgramiIds zaten sadece aktif döneme ait ID'leri içeriyor, ekstra kontrol yapmaya gerek yok
			var tumSinavTarihleri = await _context.SinavTarihleri
				.Where(s => tumIlgiliDersProgramiIds.Contains(s.DersProgramiId))
				.ToListAsync();

			// Müfredat kontrolü: Sadece müfredatta tanımlı dersleri göster
			var mufredatKrediHaritasi = DefaultKrediHaritasi();
			var mufredatDersleri = mufredatKrediHaritasi.ToDictionary(
				kvp => kvp.Key,
				kvp => new HashSet<string>(kvp.Value.Keys, StringComparer.OrdinalIgnoreCase)
			);

			// Ders bazında grupla (ders adına göre) - SADECE MÜFREDATTA TANIMLI DERSLERİ GÖSTER
			// ÖNEMLİ: Sadece aktif döneme ait dersleri göster
			// ÖNEMLİ: Ders adına göre dönem kontrolü yap (Fizik I -> Güz, Fizik II -> Bahar)
			var dersSinavTarihleri = dersProgramlari
				.Where(d => d.Donem == aktifDonem && // Sadece aktif döneme ait dersler
				           mufredatDersleri.ContainsKey(d.Sinif) && 
				           mufredatDersleri[d.Sinif].Contains(d.DersAdi) &&
				           // Ders adına göre dönem kontrolü - Fizik I sadece Güz'de, Fizik II sadece Bahar'da gösterilmeli
				           IsDersDonemeUygun(d.DersAdi, aktifDonem))
				.GroupBy(d => d.DersAdi)
				.Select(g => 
				{
					var ders = g.First();
					// Bu ders adına sahip tüm ders programı ID'lerini al
					var buDersAdinaSahipIds = dersAdiToIdsMap.ContainsKey(ders.DersAdi) 
						? dersAdiToIdsMap[ders.DersAdi] 
						: new List<int>();
					
					// Bu ID'lere sahip sınav tarihlerini bul
					var buDersSinavlari = tumSinavTarihleri
						.Where(s => buDersAdinaSahipIds.Contains(s.DersProgramiId))
						.ToList();
					
					return new
					{
						DersAdi = ders.DersAdi,
						Kredi = ders.Kredi,
						VizeTarihi = buDersSinavlari.FirstOrDefault(s => s.SinavTipi == "Vize"),
						FinalTarihi = buDersSinavlari.FirstOrDefault(s => s.SinavTipi == "Final")
					};
				})
				.OrderBy(d => d.DersAdi)
				.ToList();

			// Tüm ders programlarını bir dictionary'ye al (ID'ye göre hızlı erişim için)
			// ÖNEMLİ: Sadece aktif döneme ait ders programlarını al
			var tumDersProgramlariDict = await _context.DersProgramlari
				.Where(d => tumIlgiliDersProgramiIds.Contains(d.Id) && d.Donem == aktifDonem) // Sadece aktif döneme ait dersler
				.ToDictionaryAsync(d => d.Id, d => d);

			// Tüm sınavları tarih sırasına göre listele - SADECE MÜFREDATTA TANIMLI DERSLERİ GÖSTER
			// ÖNEMLİ: Sadece aktif döneme ait sınav tarihlerini göster
			var tumSinavlar = tumSinavTarihleri
				.Select(s => 
				{
					// Ders programı ID'sine göre ders adını bul
					var dersProgrami = tumDersProgramlariDict.ContainsKey(s.DersProgramiId) 
						? tumDersProgramlariDict[s.DersProgramiId] 
						: null;
					
					// Ders programı bulunamadıysa veya aktif döneme ait değilse atla
					if (dersProgrami == null || dersProgrami.Donem != aktifDonem)
						return null;
					
					var dersAdi = dersProgrami.DersAdi;
					var dersSinif = dersProgrami.Sinif;
					
					// Öğrencinin aldığı derslerden biri mi kontrol et
					if (!ogrenciDersAdlari.Contains(dersAdi))
						return null;
					
					// Müfredat kontrolü: Bu ders müfredatta tanımlı mı?
					if (string.IsNullOrEmpty(dersSinif) || 
					    !mufredatDersleri.ContainsKey(dersSinif) || 
					    !mufredatDersleri[dersSinif].Contains(dersAdi))
						return null;
					
					// ÖNEMLİ: Ders adına göre dönem kontrolü - Fizik I sadece Güz'de, Fizik II sadece Bahar'da gösterilmeli
					if (!IsDersDonemeUygun(dersAdi, aktifDonem))
						return null;
					
					return new
					{
						DersAdi = dersAdi,
						SinavTipi = s.SinavTipi,
						Tarih = s.Tarih,
						Saat = s.Saat,
						Salon = s.Salon,
						Aciklama = s.Aciklama
					};
				})
				.Where(s => s != null)
				.OrderBy(s => s.Tarih)
				.ThenBy(s => s.Saat)
				.ToList();

			ViewBag.DersSinavTarihleri = dersSinavTarihleri;
			ViewBag.TumSinavlar = tumSinavlar;
			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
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
			// Değişkenleri try bloğu dışında tanımla (catch bloğunda kullanılabilmesi için)
			Dictionary<string, HashSet<string>> mufredatDersleri = null;
			int sinifNumarasi = 0;
			Dictionary<string, string> ogretmenMap = new Dictionary<string, string>();
			int hedefDonem = 0;
			int hedefYil = 0;
			List<OgrenciDersKaydi> tumKayitlar = new List<OgrenciDersKaydi>();
			Dictionary<int, DersProgrami> tumDersProgramlariDict = new Dictionary<int, DersProgrami>();
			
			try
			{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğrenci rolü kontrolü - tüm öğrenciler için çalışması gerekiyor
			var isOgrenci = await _userManager.IsInRoleAsync(user, "Ogrenci");
			if (!isOgrenci)
			{
				TempData["Error"] = "Bu sayfaya erişim yetkiniz bulunmamaktadır.";
				return RedirectToAction("Index");
			}

			// Onay durumu kontrolü
			if (!user.IsApproved)
			{
				TempData["Error"] = "Hesabınız henüz onaylanmamıştır. Lütfen admin ile iletişime geçin.";
				return RedirectToAction("Index");
			}

			// Bölüm ve sınıf bilgisi eksikse, otomatik doldur - TÜM ÖĞRENCİLER İÇİN ÇALIŞMALI
			if (string.IsNullOrWhiteSpace(user.Bolum))
			{
				user.Bolum = "Bilgisayar Mühendisliği";
				try
				{
					await _userManager.UpdateAsync(user);
				}
				catch
				{
					// Hata olsa bile devam et
				}
			}
			
			if (string.IsNullOrWhiteSpace(user.Sinif))
			{
				// Email'den sınıf numarasını çıkar - TÜM FORMATLAR İÇİN ÇALIŞMALI
				// ogrenci@obs.local -> 1. Sınıf
				// ogrenci01@obs.local -> 2. Sınıf (1 % 4 = 1 -> index 1)
				// ogrenci02@obs.local -> 3. Sınıf (2 % 4 = 2 -> index 2)
				// ogrenci03@obs.local -> 4. Sınıf (3 % 4 = 3 -> index 3)
				// ogrenci04@obs.local -> 1. Sınıf (4 % 4 = 0 -> index 0)
				// ...
				var siniflar = new[] { "1. Sınıf", "2. Sınıf", "3. Sınıf", "4. Sınıf" };
				var sinif = "1. Sınıf"; // Varsayılan
				
				try
				{
					if (!string.IsNullOrWhiteSpace(user.Email))
					{
						var emailParts = user.Email.Split('@');
						if (emailParts.Length > 0)
						{
							var username = emailParts[0].Trim();
							if (username.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase))
							{
								var numaraStr = username.Substring(7); // "ogrenci" sonrası
								if (string.IsNullOrWhiteSpace(numaraStr))
								{
									// ogrenci@obs.local -> 1. Sınıf
									sinif = siniflar[0];
								}
								else
								{
									// ogrenci01, ogrenci02, ... -> numarayı parse et
									if (int.TryParse(numaraStr, out var ogrenciNo))
									{
										// ogrenciNo % 4: 0->1. Sınıf, 1->2. Sınıf, 2->3. Sınıf, 3->4. Sınıf
										sinif = siniflar[ogrenciNo % siniflar.Length];
									}
									else
									{
										sinif = siniflar[0]; // Parse edilemezse 1. Sınıf
									}
								}
							}
						}
					}
				}
				catch
				{
					// Hata olsa bile varsayılan değeri kullan
					sinif = siniflar[0];
				}
				
				user.Sinif = sinif;
				try
				{
					await _userManager.UpdateAsync(user);
				}
				catch
				{
					// Hata olsa bile devam et
				}
			}

			// Bölüm ve sınıf bilgisi kontrolü - Eğer hala boşsa varsayılan değerler kullan
			if (string.IsNullOrWhiteSpace(user.Bolum))
			{
				user.Bolum = "Bilgisayar Mühendisliği";
			}
			if (string.IsNullOrWhiteSpace(user.Sinif))
			{
				user.Sinif = "1. Sınıf";
			}
			
			// ViewBag'leri başlangıçta set et (her durumda çalışması için)
			ViewBag.DonemBazliDersler = new List<dynamic>();
			ViewBag.AktifYil = DateTime.Now.Year;
			ViewBag.AktifDonem = DateTime.Now.Month >= 9 ? 1 : 2;
			ViewBag.AlttanDersler = new List<dynamic>();
			ViewBag.UsttenDersler = new List<DersProgrami>();
			ViewBag.UsttenDersAlabilir = false;
			ViewBag.AGNO = 0.0;
			ViewBag.Ogretmenler = new Dictionary<string, string>();
			ViewBag.SecmeliKayitSayilari = new Dictionary<int, int>();

			// Aktif dönem bilgisini al - hata olsa bile devam et
			int defaultYil, defaultDonem;
			try
			{
				var (yil, aktifDonem) = await GetAktifDonemAsync();
				defaultYil = yil;
				defaultDonem = aktifDonem;
			}
			catch
			{
				// Hata durumunda varsayılan değerler
				defaultYil = DateTime.Now.Year;
				defaultDonem = DateTime.Now.Month >= 9 ? 1 : 2;
			}
			
			hedefDonem = donem ?? defaultDonem;
			hedefYil = akademikYil ?? defaultYil;

			// Ders kayıt zamanı kontrolü - eğer aktif değilse öğrenci ders seçimi yapamasın
			var kayitZamaniAktif = await IsDersKayitZamaniAktif(hedefYil, hedefDonem);
			if (!kayitZamaniAktif)
			{
				ViewBag.KayitZamaniUyari = "Ders kayıt zamanı henüz açılmamış veya kapanmıştır. Ders seçimi yapamazsınız.";
				ViewBag.KayitZamaniAktif = false; // Form submit'i engellemek için
			}
			else
			{
				ViewBag.KayitZamaniAktif = true;
			}

			// AGNO hesapla - hata olsa bile devam et
			double agno = 0.0;
			try
			{
				agno = CalculateAGNO(user.Id);
			}
			catch
			{
				// Hata durumunda 0.0 kullan
			}
			ViewBag.AGNO = agno;

			// Her dönem için o dönemdeki zorunlu dersleri göster (müfredata göre)
			// FF dersler de ait oldukları dönemde gösterilmeli
			mufredatDersleri = GetMufredatDersleri();
			sinifNumarasi = ParseSinif(user.Sinif);
			var donemBazliDersler = new List<dynamic>();
			
			try
			{
				// Öğrencinin tüm ders kayıtlarını getir
				tumKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id)
					.ToListAsync();

				// Tüm ders programlarını bir kerede getir (performans için)
				var tumDersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
				// tumDersProgramlariDict zaten yukarıda tanımlı
				if (tumDersProgramiIds.Any())
				{
					var tumDersProgramlari = await _context.DersProgramlari
						.Where(d => tumDersProgramiIds.Contains(d.Id))
						.ToListAsync();
					tumDersProgramlariDict = tumDersProgramlari.ToDictionary(d => d.Id, d => d);
				}

				// Öğrencinin kayıtlarını ders adına göre grupla (en son notu almak için)
				// Kayıtları ders adı + akademik yıl + dönem kombinasyonuna göre sakla
				// Öğrenci bazında gruplama yap - aynı ders adı + akademik yıl + dönem için tek bir kayıt seç
				var kayitMap = new Dictionary<(string DersAdi, int AkademikYil, int Donem), (OgrenciDersKaydi Kayit, DersProgrami Ders)>();
				
				// Önce öğrenci bazında gruplama yap
				var gruplanmisKayitlar = tumKayitlar
					.Where(k => tumDersProgramlariDict.ContainsKey(k.DersProgramiId))
					.GroupBy(k => new { 
						DersAdi = tumDersProgramlariDict[k.DersProgramiId].DersAdi, 
						AkademikYil = k.AkademikYil, 
						Donem = k.Donem 
					})
					.Select(g => g
						.OrderByDescending(k => !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-") // Önce harf notu girilmiş kayıtlar
						.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
						.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
						.First())
					.ToList();
				
				foreach (var kayit in gruplanmisKayitlar)
				{
					var ders = tumDersProgramlariDict[kayit.DersProgramiId];
					var key = (ders.DersAdi, kayit.AkademikYil, kayit.Donem);
					kayitMap[key] = (kayit, ders);
				}

				// FF dersleri ders programına göre grupla (ait oldukları dönem için)
				var ffDerslerByDonem = new Dictionary<(string Sinif, int Donem), List<(OgrenciDersKaydi Kayit, DersProgrami Ders)>>();
				foreach (var kayit in tumKayitlar.Where(k => k.HarfNotu == "FF"))
				{
					if (tumDersProgramlariDict.ContainsKey(kayit.DersProgramiId))
					{
						var ders = tumDersProgramlariDict[kayit.DersProgramiId];
						var key = (ders.Sinif, ders.Donem);
						if (!ffDerslerByDonem.ContainsKey(key))
						{
							ffDerslerByDonem[key] = new List<(OgrenciDersKaydi, DersProgrami)>();
						}
						ffDerslerByDonem[key].Add((kayit, ders));
					}
				}

				// Öğrencinin başlangıç yılını belirle
				// Önce öğrencinin ilk ders kaydından al, yoksa sınıfına göre hesapla
				var baslangicYili = defaultYil - (sinifNumarasi - 1);
				if (tumKayitlar.Any())
				{
					var ilkKayit = tumKayitlar.OrderBy(k => k.AkademikYil).ThenBy(k => k.Donem).First();
					baslangicYili = ilkKayit.AkademikYil;
					// Eğer ilk kayıt Bahar dönemindeyse, başlangıç yılı bir önceki yıl olmalı (Güz'den başlamış olmalı)
					if (ilkKayit.Donem == 2)
					{
						baslangicYili = ilkKayit.AkademikYil - 1;
					}
				}
				
				// Öğretmen bilgilerini önceden getir (öğrencinin kayıt olduğu derslerden)
				var tumOgretmenIds = tumDersProgramlariDict.Values.Select(d => d.OgretmenId).Distinct().ToList();
				// ogretmenMap zaten yukarıda tanımlı (satır 523)
				foreach (var ogretmenId in tumOgretmenIds)
				{
					try
					{
						var ogretmen = await _userManager.FindByIdAsync(ogretmenId);
						ogretmenMap[ogretmenId] = ogretmen?.Email ?? "Bilinmiyor";
					}
					catch
					{
						ogretmenMap[ogretmenId] = "Bilinmiyor";
					}
				}
				
				// Her yarıyıl için dersleri hazırla (1. Yarıyıl'dan başlayarak)
				for (int yariyil = 1; yariyil <= sinifNumarasi * 2; yariyil++)
				{
					// Yarıyıla göre akademik yıl ve dönem hesapla
					// Yarıyıl 1: baslangicYili, Güz (Donem=1)
					// Yarıyıl 2: baslangicYili, Bahar (Donem=2)
					// Yarıyıl 3: baslangicYili+1, Güz (Donem=1)
					// Yarıyıl 4: baslangicYili+1, Bahar (Donem=2)
					var yariyilAkademikYil = baslangicYili + ((yariyil - 1) / 2);
					var yariyilDonem = ((yariyil - 1) % 2) + 1; // 1 = Güz, 2 = Bahar
					
					// Bu yarıyılda hangi sınıfın dersleri gösterilecek?
					var oDonemdekiSinif = ((yariyil - 1) / 2) + 1; // 1, 2, 3, 4
					var oDonemdekiSinifAdi = $"{oDonemdekiSinif}. Sınıf";
					
					// Bu dönem için zorunlu dersleri getir (müfredata göre)
					var donemZorunluDersleri = await _context.DersProgramlari
						.Where(d => d.Bolum == user.Bolum && 
						           d.Sinif == oDonemdekiSinifAdi && 
						           d.Donem == yariyilDonem &&
						           !d.IsSecmeli &&
						           mufredatDersleri.ContainsKey(oDonemdekiSinifAdi) && 
						           mufredatDersleri[oDonemdekiSinifAdi].Contains(d.DersAdi))
						.ToListAsync();
					
					// Bu dönemdeki zorunlu derslerin öğretmen bilgilerini de ekle
					foreach (var ders in donemZorunluDersleri)
					{
						if (!ogretmenMap.ContainsKey(ders.OgretmenId))
						{
							try
							{
								var ogretmen = await _userManager.FindByIdAsync(ders.OgretmenId);
								ogretmenMap[ders.OgretmenId] = ogretmen?.Email ?? "Bilinmiyor";
							}
							catch
							{
								ogretmenMap[ders.OgretmenId] = "Bilinmiyor";
							}
						}
					}

					// Eski dummy dersleri filtrele
					// ÖNEMLİ: Ders adına göre dönem kontrolü yap (Fizik I -> Güz, Fizik II -> Bahar)
					donemZorunluDersleri = donemZorunluDersleri
						.Where(d => !d.DersAdi.StartsWith("Ders ") && 
						           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
						           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
						           // Ders adına göre dönem kontrolü - Fizik I sadece Güz'de, Fizik II sadece Bahar'da gösterilmeli
						           IsDersDonemeUygun(d.DersAdi, yariyilDonem))
						.ToList();

					// Bu dönem için ders listesi hazırla
					var donemDersleri = new List<dynamic>();
					var eklenenDersAdlari = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					
					// Zorunlu dersleri ekle - sadece öğrencinin gerçekten aldığı dersleri göster
					foreach (var ders in donemZorunluDersleri)
					{
						// Temel Elektronik dersini hiçbir öğrencide gösterme
						if (ders.DersAdi.Equals("Temel Elektronik", StringComparison.OrdinalIgnoreCase))
						{
							continue;
						}
						
						// Aynı ders adı zaten eklenmişse atla
						if (eklenenDersAdlari.Contains(ders.DersAdi))
						{
							continue;
						}
						
						// ÖNEMLİ: Ders adına göre dönem kontrolü - Fizik I sadece Güz'de, Fizik II sadece Bahar'da gösterilmeli
						if (!IsDersDonemeUygun(ders.DersAdi, yariyilDonem))
						{
							continue; // Bu ders bu döneme ait değil, atla
						}
						
						// Öğrencinin bu ders için bu dönemdeki kaydını bul
						var key = (ders.DersAdi, yariyilAkademikYil, yariyilDonem);
						var kayitBilgisi = kayitMap.ContainsKey(key) ? kayitMap[key] : (Kayit: (OgrenciDersKaydi)null, Ders: (DersProgrami)null);
						
						// Sadece öğrencinin gerçekten aldığı dersleri göster (kayıt varsa)
						// Eğer kayıt yoksa, bu ders o dönemde alınmamış demektir, gösterme
						if (kayitBilgisi.Kayit == null)
						{
							continue; // Bu ders bu dönemde alınmamış, gösterme
						}
						
						// ÖNEMLİ: Kayıt dönemi bu yarıyılın dönemiyle eşleşmeli
						if (kayitBilgisi.Kayit.Donem != yariyilDonem || kayitBilgisi.Kayit.AkademikYil != yariyilAkademikYil)
						{
							continue; // Bu kayıt bu döneme ait değil, atla
						}
						
						// ÖNEMLİ: Ders programı dönemi de kontrol et
						if (kayitBilgisi.Ders != null && kayitBilgisi.Ders.Donem != yariyilDonem)
						{
							continue; // Ders programı dönemi bu yarıyılın dönemiyle eşleşmiyor, atla
						}
						
						var harfNotu = kayitBilgisi.Kayit.HarfNotu ?? "-";
						
						donemDersleri.Add(new
						{
							DersAdi = ders.DersAdi,
							HarfNotu = harfNotu,
							Kredi = ders.Kredi,
							DersProgramiId = ders.Id,
							OgretmenId = ders.OgretmenId,
							OgretmenEmail = ogretmenMap.ContainsKey(ders.OgretmenId) ? ogretmenMap[ders.OgretmenId] : "Bilinmiyor",
							IsAlttan = kayitBilgisi.Kayit.IsAlttan,
							IsUstten = kayitBilgisi.Kayit.IsUstten,
							IsSecmeli = false
						});
						eklenenDersAdlari.Add(ders.DersAdi);
					}
					
					// FF dersleri de ekle (ait oldukları dönemde) - sadece gerçekten FF alınan dersler
					// ÖNEMLİ: FF dersleri sadece ait oldukları dönemde gösterilmeli
					var ffKey = (oDonemdekiSinifAdi, yariyilDonem);
					if (ffDerslerByDonem.ContainsKey(ffKey))
					{
						foreach (var (ffKayit, ffDers) in ffDerslerByDonem[ffKey])
						{
							// Temel Elektronik dersini hiçbir öğrencide gösterme
							if (ffDers.DersAdi.Equals("Temel Elektronik", StringComparison.OrdinalIgnoreCase))
							{
								continue;
							}
							
							// ÖNEMLİ: FF dersinin kayıt dönemi bu yarıyılın dönemiyle eşleşmeli
							if (ffKayit.Donem != yariyilDonem || ffKayit.AkademikYil != yariyilAkademikYil)
							{
								continue; // Bu FF dersi bu döneme ait değil, atla
							}
							
							// ÖNEMLİ: Ders adına göre dönem kontrolü - Fizik I sadece Güz'de, Fizik II sadece Bahar'da gösterilmeli
							if (!IsDersDonemeUygun(ffDers.DersAdi, yariyilDonem))
							{
								continue; // Bu FF dersi bu döneme ait değil, atla
							}
							
							// ÖNEMLİ: Ders programı dönemi de kontrol et
							if (ffDers.Donem != yariyilDonem)
							{
								continue; // Ders programı dönemi bu yarıyılın dönemiyle eşleşmiyor, atla
							}
							
							// Eğer bu ders zaten zorunlu dersler listesinde yoksa ekle (seçmeli FF olabilir)
							if (!eklenenDersAdlari.Contains(ffDers.DersAdi))
							{
								donemDersleri.Add(new
								{
									DersAdi = ffDers.DersAdi,
									HarfNotu = "FF",
									Kredi = ffDers.Kredi,
									DersProgramiId = ffDers.Id,
									OgretmenId = ffDers.OgretmenId,
									OgretmenEmail = ogretmenMap.ContainsKey(ffDers.OgretmenId) ? ogretmenMap[ffDers.OgretmenId] : "Bilinmiyor",
									IsAlttan = true,
									IsUstten = false,
									IsSecmeli = ffDers.IsSecmeli
								});
								eklenenDersAdlari.Add(ffDers.DersAdi);
							}
						}
					}

					if (donemDersleri.Any())
					{
						donemBazliDersler.Add(new
						{
							Yariyil = yariyil,
							AkademikYil = yariyilAkademikYil,
							Donem = yariyilDonem,
							DonemAd = yariyilDonem == 1 ? "Güz" : "Bahar",
							Dersler = donemDersleri.OrderBy(d => ((dynamic)d).DersAdi).ToList()
						});
					}
				}
			}
			catch (Exception ex)
			{
				// Hata durumunda boş liste kullan
				donemBazliDersler = new List<dynamic>();
			}

			ViewBag.DonemBazliDersler = donemBazliDersler;
			ViewBag.AktifYil = hedefYil;
			ViewBag.AktifDonem = hedefDonem;

			// Alttan dersleri getir (FF olan dersler) - Sadece hedef döneme ait olanlar
			// FF ders Güz döneminden ise sadece Güz'de, Bahar döneminden ise sadece Bahar'da alınabilir
			// ÖNEMLİ: FF dersin orijinal dönemi (ders programındaki Donem) ile aktif dönem (hedefDonem) eşleşmeli
			// ÖNEMLİ: FF'ler bir sonraki akademik yılın aynı döneminde gözükmeli
			// Örneğin: 2020 Bahar'da FF aldıysa, 2021 Bahar'da gözükmeli (2020 Bahar'da gözükmemeli)
			// Örneğin: 2020 Bahar'da FF aldıysa, 2021 Bahar'da gözükmeli (2020 Bahar'da gözükmemeli)
			var tumAlttanDersler = await GetAlttanDersler(user.Id);

			// Sınıf tekrarı yapan öğrenciler için (veya genel mantık):
			// Öğrencinin bulunduğu sınıftan daha düşük sınıflara ait FF dersler "Alttan" sayılır.
			// Öğrencinin bulunduğu sınıfa ait FF dersler ise "Alttan" değil, "Zorunlu Tekrar" (Normal Ders) sayılır.
			// Bu sayede sınıf tekrarı yapan öğrenci (ömr 1. sınıf), 1. sınıf FF dersini "Alttan" kutusunda değil, normal listede görür.
			// Ve JS tarafındaki "Önce alttan dersi seçmelisin" engeline takılmaz.
			// sinifNumarasi zaten yukarıda tanımlı
			tumAlttanDersler = tumAlttanDersler.Where(k => k.DersProgrami != null && ParseSinif(k.DersProgrami.Sinif) < sinifNumarasi).ToList();

			// ÖNEMLİ: Eğer öğrenci FF aldığı dersi daha sonra verip geçtiyse (Not > 1.0), bu ders artık ALTTAN ders değildir.
			// Alttan dersler listesinden çıkarılmalıdır.
			tumAlttanDersler = tumAlttanDersler.Where(ff => {
				var dersAdi = ff.DersProgrami.DersAdi;
				
				// Bu dersin tüm kayıtlarına bak (tumKayitlar metodun başında çekilmişti)
				var enYuksekNot = tumKayitlar
					.Where(k => tumDersProgramlariDict.ContainsKey(k.DersProgramiId) && 
							   tumDersProgramlariDict[k.DersProgramiId].DersAdi == dersAdi)
					.Select(k => HarfNotuToPuan(k.HarfNotu))
					.Where(p => p.HasValue)
					.Select(p => p.Value)
					.DefaultIfEmpty(-1)
					.Max();
				
				// Eğer en yüksek not 1.0'dan büyükse (DD'den yüksekse, yani DC ve üzeri), bu ders geçilmiştir.
				// FF kaydı olsa bile alttan ders olarak gösterilmemelidir.
				if (enYuksekNot > 1.0)
				{
					return false;
				}
				
				return true;
			}).ToList();

			var alttanDersProgramiIds = tumAlttanDersler.Select(k => k.DersProgramiId).Distinct().ToList();
			var alttanDersProgramlari = await _context.DersProgramlari
				.Where(d => alttanDersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var alttanDersMap = alttanDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// Sadece hedef döneme ait FF dersleri göster
			// FF dersin orijinal dönemi (ders programındaki Donem) ile hedef dönem (hedefDonem) eşleşmeli
			// ÖNEMLİ: FF dersin kayıt yılı ve dönemi ile hedef yıl ve dönem aynıysa gözükmemeli
			// Bir sonraki akademik yılın aynı döneminde gözükmeli
			var alttanDerslerDetay = tumAlttanDersler
				.Select(k => new
				{
					Kayit = k,
					Ders = alttanDersMap.ContainsKey(k.DersProgramiId) ? alttanDersMap[k.DersProgramiId] : null
				})
				.Where(x => x.Ders != null && 
				           x.Ders.Donem == hedefDonem && // Ders programındaki dönem ile hedef dönem eşleşmeli
				           !(x.Kayit.AkademikYil == hedefYil && x.Kayit.Donem == hedefDonem)) // FF dersin kayıt yılı ve dönemi hedef yıl ve dönemle aynıysa gözükmemeli
				.ToList();

			ViewBag.AlttanDersler = alttanDerslerDetay;

			// Dönem tekrar kontrolü
			var donemTekrarGerekli = CheckDonemTekrar(user.Id);
			ViewBag.DonemTekrarGerekli = donemTekrarGerekli;

			// Çapraza kalma kontrolü
			var caprazaKaldiMi = CheckCaprazaKalma(user.Id);
			ViewBag.CaprazaKaldiMi = caprazaKaldiMi;
			string? oncekiSinif = null;
			
			if (caprazaKaldiMi)
			{
				// Çapraza kalma durumunda bir önceki sınıfın bilgilerini al
				var sonIkiDonemBilgileri = GetSonIkiDonemSiniflari(user.Id);
				if (sonIkiDonemBilgileri.Count == 2)
				{
					oncekiSinif = sonIkiDonemBilgileri[1]; // Bir önceki dönemin sınıfı
					// ÖNEMLİ: Bir önceki sınıfın FF derslerini gösterirken hedef döneme ait olanları göstereceğiz
					// Örneğin: 1. sınıf Bahar'da FF aldıysa, 2. sınıf Bahar'da bu FF derslerini göster
				}
			}

			// Aynı sınıfta iki dönem üst üste 2 altında → Sınıf tekrarı (dönem tekrarı yapamaz)
			if (donemTekrarGerekli && !caprazaKaldiMi)
			{
				// TempData["Error"] = "Son iki dönem üst üste AGNO'nuz 2.0'ın altında kaldığı için sınıf tekrarı yapmanız gerekmektedir. Ders seçimi yapamazsınız.";
				// return RedirectToAction("Index"); // YORUM SATIRI: Kullanıcı isteği üzerine sınıf tekrarı yapan öğrencilerin ders seçebilmesi sağlandı.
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
			ViewBag.CaprazaKaldiMi = caprazaKaldiMi;
			ViewBag.OncekiSinif = oncekiSinif;

			// 3. ve 4. sınıf için seçmeli derslerin olup olmadığını kontrol et ve yoksa oluştur
			if ((user.Sinif == "3. Sınıf" || user.Sinif == "4. Sınıf") && !caprazaKaldiMi)
			{
				await EnsureSecmeliDerslerForOgrenciAsync(user.Sinif, hedefYil, hedefDonem);
			}

			// Çapraza kalan öğrenciler için bir önceki sınıfın FF derslerini getir
			var caprazaFFDersleri = new List<DersProgrami>();
			if (caprazaKaldiMi && !string.IsNullOrEmpty(oncekiSinif))
			{
				// Bir önceki sınıfın FF derslerini bul
				// ÖNEMLİ: Bir önceki sınıfın hangi döneminde FF aldığını bulmalıyız
				// Örneğin: 1. sınıf Bahar'da FF aldıysa, 2. sınıf Bahar'da bu FF derslerini göstermeliyiz
				// Çapraza kalma durumu: 1. sınıf Bahar (AGNO < 2.00) + 2. sınıf Güz (AGNO < 2.00)
				// Şimdi 2. sınıf Bahar'a geçti, 1. sınıf Bahar'daki FF derslerini vermek zorunda
				
				// Önce bir önceki sınıfın FF derslerini bul (gerçekten FF aldığı dersler)
				var oncekiSinifFFKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id && 
					           k.HarfNotu == "FF")
					.ToListAsync();

				// FF derslerin ders programı bilgilerini getir
				var oncekiSinifFFDersProgramiIds = oncekiSinifFFKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
				var oncekiSinifFFDersProgramlari = await _context.DersProgramlari
					.Where(d => oncekiSinifFFDersProgramiIds.Contains(d.Id) &&
					           d.Sinif == oncekiSinif &&
					           d.Bolum == user.Bolum)
					.ToListAsync();

				var oncekiSinifFFDersMap = oncekiSinifFFDersProgramlari.ToDictionary(d => d.Id, d => d);

				// Bir önceki sınıfın FF derslerinden sadece hedef döneme ait olanları göster
				// Örneğin: 1. sınıf Bahar'da FF aldıysa, 2. sınıf Bahar'da bu FF derslerini göster
				// ÖNEMLİ: FF dersin ait olduğu dönem (ders programındaki Donem) ile hedef dönem eşleşmeli
				// ÖNEMLİ: FF dersin kayıt yılı ve dönemi ile hedef yıl ve dönem aynıysa gözükmemeli
				// Bir sonraki akademik yılın aynı döneminde gözükmeli
				// Ayrıca öğrencinin gerçekten FF aldığı dersleri kontrol et (en son not geçerli)
				var oncekiSinifFFDersAdlari = oncekiSinifFFKayitlari
					.Where(k => oncekiSinifFFDersMap.ContainsKey(k.DersProgramiId) &&
					           !(k.AkademikYil == hedefYil && k.Donem == hedefDonem)) // FF dersin kayıt yılı ve dönemi hedef yıl ve dönemle aynıysa gözükmemeli
					.GroupBy(k => oncekiSinifFFDersMap[k.DersProgramiId].DersAdi)
					.Select(g => g.OrderByDescending(k => k.KayitTarihi).First()) // En son FF kaydı
					.Where(k => oncekiSinifFFDersMap.ContainsKey(k.DersProgramiId) &&
					           oncekiSinifFFDersMap[k.DersProgramiId].Donem == hedefDonem) // Hedef döneme ait
					.Select(k => oncekiSinifFFDersMap[k.DersProgramiId].DersAdi)
					.ToHashSet(StringComparer.OrdinalIgnoreCase);

				caprazaFFDersleri = oncekiSinifFFDersProgramlari
					.Where(d => d.Donem == hedefDonem && // Hedef döneme ait FF derslerini göster
					           oncekiSinifFFDersAdlari.Contains(d.DersAdi) && // Gerçekten FF aldığı dersler
					           !d.DersAdi.StartsWith("Ders ") && 
					           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
					           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
					.ToList();
			}

			// Normalizasyon: user.Sinif değerini standart formata (1. Sınıf, 2. Sınıf...) zorla
			// Bu, encoding (ı/i) veya boşluk kaynaklı eşleşme sorunlarını çözer
			var normalizedSinif = $"{sinifNumarasi}. Sınıf";

			// Kendi dönemine ait dersleri getir (önce veritabanından çek, sonra bellekte filtrele)
			// ÖNEMLİ: Çapraza kalan öğrenciler kendi sınıfının derslerini alamaz, sadece bir önceki sınıfın FF derslerini alabilir
			// ÖNEMLİ: Veritabanında yanlış Donem değeri olabileceği için hem Donem=1 hem Donem=2 derslerini çekiyoruz
			// Sonra ders adına göre dönem kontrolü yaparak doğru olanları filtreleyeceğiz
			var tumDerslerDb = await _context.DersProgramlari
				.Where(d => d.Bolum == user.Bolum && 
				           (d.Sinif == user.Sinif || d.Sinif == normalizedSinif || d.Sinif.StartsWith($"{sinifNumarasi}.")) && 
				           (d.Donem == 1 || d.Donem == 2)) // Hem Güz hem Bahar derslerini çek (yanlış Donem değeri olabilir)
				.ToListAsync();

			// Eski dummy dersleri filtrele - bellekte
			// ÖNEMLİ: Ders adına göre dönem kontrolü yaparak doğru dönemdeki dersleri filtrele
			// Bu kontrol veritabanındaki Donem değerinden daha güvenilir
			var tumDersler = tumDerslerDb
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) && // "1. Sınıf Ders 1-1" formatını filtrele
				           // ÖNEMLİ: "Otomata Teorisi" kesinlikle Güz döneminde filtrelenmeli
				           !(hedefDonem == 1 && d.DersAdi.Equals("Otomata Teorisi", StringComparison.OrdinalIgnoreCase)) &&
				           // ÖNEMLİ: Ders adına göre dönem kontrolü - bu kontrol veritabanındaki Donem değerinden önce gelir
				           // Örneğin "Otomata Teorisi" Bahar döneminde olmalı ama veritabanında Donem=1 olabilir
				           // Bu yüzden sadece IsDersDonemeUygun kontrolü yeterlidir
				           IsDersDonemeUygun(d.DersAdi, hedefDonem))
				.OrderByDescending(d => d.IsSecmeli)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Çapraza kalan öğrenciler için: Kendi sınıfının derslerini kaldır, bir önceki sınıfın FF derslerini ekle
			if (caprazaKaldiMi && caprazaFFDersleri.Any())
			{
				tumDersler = caprazaFFDersleri; // Sadece bir önceki sınıfın FF derslerini göster
				ViewBag.CaprazaFFDersleri = true;
				ViewBag.OncekiSinif = oncekiSinif;
			}
			else
			{
				ViewBag.CaprazaFFDersleri = false;
			}

			// Üstten ders alma kontrolü (MADDE 15/4: AGNO >= 2.50 ve alttan ders yoksa)
			// ÖNEMLİ: 1. sınıf öğrencileri hiçbir şartta üstten ders alamaz
			// Alttan dersi olan hiç kimse üstten ders alamaz (sadece hedef dönem değil, tüm alttan dersler kontrol edilir)
			var hedefDonemAlttanDersler = tumAlttanDersler.Where(k => k.Donem == hedefDonem).ToList();
			// 1. sınıf öğrencileri üstten ders alamaz, 2. sınıf ve üzeri AGNO >= 2.50 ve alttan ders yoksa üstten ders alabilir
			var usttenDersAlabilir = sinifNumarasi > 1 && agno >= 2.50 && !tumAlttanDersler.Any(); // Tüm alttan dersler kontrol edilir
			ViewBag.UsttenDersAlabilir = usttenDersAlabilir;

			// Üstten dersler (bir üst sınıfın dersleri)
			var usttenDersler = new List<DersProgrami>();
			// sinifNumarasi zaten yukarıda tanımlı (satır 521)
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
					// ÖNEMLİ: Dönem kontrolünü bir kez daha yap (ekstra güvenlik için)
					usttenDersler = usttenDerslerDb
						.Where(d => d.Donem == hedefDonem && // Dönem kontrolü - kesinlikle hedef döneme ait olmalı
						           !d.DersAdi.StartsWith("Ders ") && 
						           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
						           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını filtrele
						.OrderBy(d => d.DersAdi)
						.ToList();
				}
			}
			ViewBag.UsttenDersler = usttenDersler;

			// ogretmenMap zaten yukarıda tanımlı (satır 592), sadece eksik öğretmenleri ekle
			foreach (var ders in tumDersler.Concat(usttenDersler))
			{
				if (!ogretmenMap.ContainsKey(ders.OgretmenId))
				{
					var ogretmen = await _userManager.FindByIdAsync(ders.OgretmenId);
					ogretmenMap[ders.OgretmenId] = ogretmen?.Email ?? "Bilinmiyor";
				}
			}
			ViewBag.Ogretmenler = ogretmenMap;

			// Mevcut kayıtları kontrol et (sadece seçmeli dersler için kontenjan sayısı için kullanılacak)
			var mevcutKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
				.ToListAsync();

			// Mevcut kayıtlardaki ders ID'lerini seçili olarak işaretle (başarılı kayıt sonrası seçimleri göstermek için)
			var seciliIds = mevcutKayitlar.Select(k => k.DersProgramiId).ToList();

			// TempData'dan seçilen dersleri al (SADECE hata durumunda seçimleri korumak için)
			// Eğer TempData varsa VE mevcut kayıt yoksa, TempData'yı kullan (hata durumunda seçimleri korumak için)
			// Aksi halde mevcut kayıtları kullan (normal durum)
			if ((TempData["SelectedDersIds"] != null || TempData["SelectedAlttanDersIds"] != null || TempData["SelectedUsttenDersIds"] != null) && !mevcutKayitlar.Any())
			{
				seciliIds = new List<int>();
				if (TempData["SelectedDersIds"] != null)
				{
					var selectedDersIdsStr = TempData["SelectedDersIds"].ToString();
					if (!string.IsNullOrEmpty(selectedDersIdsStr))
					{
						seciliIds.AddRange(selectedDersIdsStr.Split(',').Where(s => !string.IsNullOrEmpty(s)).Select(int.Parse));
					}
				}
				if (TempData["SelectedAlttanDersIds"] != null)
				{
					var selectedAlttanDersIdsStr = TempData["SelectedAlttanDersIds"].ToString();
					if (!string.IsNullOrEmpty(selectedAlttanDersIdsStr))
					{
						seciliIds.AddRange(selectedAlttanDersIdsStr.Split(',').Where(s => !string.IsNullOrEmpty(s)).Select(int.Parse));
					}
				}
				if (TempData["SelectedUsttenDersIds"] != null)
				{
					var selectedUsttenDersIdsStr = TempData["SelectedUsttenDersIds"].ToString();
					if (!string.IsNullOrEmpty(selectedUsttenDersIdsStr))
					{
						seciliIds.AddRange(selectedUsttenDersIdsStr.Split(',').Where(s => !string.IsNullOrEmpty(s)).Select(int.Parse));
					}
				}
				seciliIds = seciliIds.Distinct().ToList();
			}

			// Seçmeli dersler için mevcut kayıt sayılarını hesapla
			// ÖNEMLİ: Sadece hedef döneme ait seçmeli dersleri göster
			// ÖNEMLİ: Veritabanındaki Donem değeri yanlış olabilir, bu yüzden IsDersDonemeUygun kontrolü yeterlidir
			var secmeliDersler = tumDersler
				.Where(d => d.IsSecmeli && IsDersDonemeUygun(d.DersAdi, hedefDonem)) // Ders adına göre dönem kontrolü
				.ToList();
			var secmeliKayitSayilari = new Dictionary<int, int>();
			foreach (var ders in secmeliDersler)
			{
				var kayitSayisi = await _context.OgrenciDersKayitlari
					.Where(k => k.DersProgramiId == ders.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
					.CountAsync();
				secmeliKayitSayilari[ders.Id] = kayitSayisi;
			}
			ViewBag.SecmeliKayitSayilari = secmeliKayitSayilari;

			// Seçmeli dersleri grupla (SecmeliGrupId'ye göre)
			var secmeliDersGruplari = secmeliDersler
				.Where(d => d.SecmeliGrupId.HasValue)
				.GroupBy(d => d.SecmeliGrupId.Value)
				.Select(g => new
				{
					GrupId = g.Key,
					Dersler = g.OrderBy(d => d.Id).ToList() // İki ders: ilk ders ve ikinci ders
				})
				.ToList();
			ViewBag.SecmeliDersGruplari = secmeliDersGruplari;

			// mufredatDersleri zaten yukarıda tanımlı (satır 520)
			// Zorunlu dersleri sadece müfredat panelindeki derslerden filtrele
			// ÖNEMLİ: Sadece hedef döneme ait zorunlu dersleri göster
			// Ders adına göre dönem kontrolü yap (Fizik I -> Güz, Fizik II -> Bahar)
			// Aynı ders adından birden fazla varsa sadece birini al (duplicate'leri kaldır)
			// ÖNEMLİ: "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir, seçmeli değil!
			// ÖNEMLİ: Veritabanındaki Donem değeri yanlış olabilir, bu yüzden sadece IsDersDonemeUygun kontrolü yeterlidir
			// ÖNEMLİ: Alttan dersler listesinde olan dersleri zorunlu derslerden çıkar (mükerrer olmasın)
			var alttanDersIds = hedefDonemAlttanDersler.Select(k => k.DersProgramiId).ToHashSet();
			
			var zorunluDersler = tumDersler
				.Where(d => {
					// Alttan derslerde varsa zorunlu listesinde gösterme
					if (alttanDersIds.Contains(d.Id))
					{
						return false;
					}
					
					// Seçmeli ders kontrolü - "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir
					var isSecmeli = d.IsSecmeli;
					if (d.DersAdi.Contains("Seçmeli Tasarım", StringComparison.OrdinalIgnoreCase))
					{
						isSecmeli = false; // "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir
					}
					
					// Temel filtrelemeler
					var basicFilter = !isSecmeli && 
					       mufredatDersleri.ContainsKey(normalizedSinif) && 
					       mufredatDersleri[normalizedSinif].Contains(d.DersAdi) &&
					       // ÖNEMLİ: "Otomata Teorisi" kesinlikle Güz döneminde filtrelenmeli
					       !(hedefDonem == 1 && d.DersAdi.Equals("Otomata Teorisi", StringComparison.OrdinalIgnoreCase)) &&
					       // ÖNEMLİ: Ders adına göre dönem kontrolü
					       IsDersDonemeUygun(d.DersAdi, hedefDonem);
					
					if (!basicFilter) return false;

					// DC ve üzeri (DD'den yüksek) not alınan dersleri filtrele
					// Kullanıcı talebi: "DD ve altı (FF, DD) olan dersleri tekrar olarak almalı, üst notlar (DC, CC...) geçmiş olarak kabul edilmeli"
					// HarfNotuToPuan: FF=0, DD=1.0, DC=1.5, ...
					// Dolayısıyla Not > 1.0 ise geçmiş sayılır.
					var enYuksekNot = tumKayitlar
						.Where(k => tumDersProgramlariDict.ContainsKey(k.DersProgramiId) && 
								   tumDersProgramlariDict[k.DersProgramiId].DersAdi == d.DersAdi)
						.Select(k => HarfNotuToPuan(k.HarfNotu))
						.Where(p => p.HasValue)
						.Select(p => p.Value)
						.DefaultIfEmpty(-1)
						.Max(); // Hiç not yoksa -1 döner

					if (enYuksekNot > 1.0)
					{
						return false; // Alınmış ve DC(1.5) veya üzeri ile geçilmiş
					}

					return true;
				})
				.GroupBy(d => d.DersAdi)
				.Select(g => g.First()) // Aynı ders adından sadece birini al
				.ToList();

			// ÖNEMLİ: Sınıf tekrarı yapan ve 1. sınıftan büyük olan öğrenciler (örn: 2. Sınıf)
			// Kendi dönemlerinin (2. sınıf) zorunlu ve seçmeli derslerini göremezler.
			// Sadece alttan (1. sınıf) derslerini alabilirler.
			// 1. sınıf öğrencileri hariç (onlar zaten 1. sınıfı tekrar ediyor)
			if (donemTekrarGerekli && sinifNumarasi > 1)
			{
				zorunluDersler.Clear();
				secmeliDersler.Clear();
				ViewBag.SecmeliDersGruplari = new List<dynamic>();
			}

			// Her sınıf için standart kredi: 30 kredi (1. ve 2. sınıf için 30, 3. ve 4. sınıf için 30)
			var toplamGerekenKredi = 30;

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
				MevcutToplamKredi = mevcutKayitlar.Sum(k => k.Kredi),
				ToplamGerekenKredi = toplamGerekenKredi // Her sınıf için 30 kredi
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
				// Hata durumunda detaylı bilgi ile sayfayı göster
				// Tüm öğrenciler için çalışması gerekiyor, bu yüzden Index'e yönlendirmek yerine
				// Boş bir model ile sayfayı göster ve hata mesajı ver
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
				
				// ViewBag'leri boş değerlerle set et (null reference exception'ı önlemek için)
				ViewBag.DonemBazliDersler = new List<dynamic>();
				ViewBag.AktifYil = DateTime.Now.Year;
				ViewBag.AktifDonem = DateTime.Now.Month >= 9 ? 1 : 2;
				ViewBag.AlttanDersler = new List<dynamic>();
				ViewBag.UsttenDersler = new List<DersProgrami>();
				ViewBag.UsttenDersAlabilir = false;
				ViewBag.AGNO = 0.0;
				ViewBag.Ogretmenler = new Dictionary<string, string>();
				ViewBag.SecmeliKayitSayilari = new Dictionary<int, int>();
				ViewBag.ErrorMessage = $"Bir hata oluştu: {ex.Message}. Lütfen admin ile iletişime geçin.";
				
				return View("DersAlma", emptyModel);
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

			var hedefDonem = donem;
			var hedefYil = akademikYil;

			// Grade Filtering için gerekli verileri çek
			var tumKayitlarSubmit = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id)
				.ToListAsync();

			var tumDersProgramiIdsSubmit = tumKayitlarSubmit.Select(k => k.DersProgramiId).Distinct().ToList();
			var tumDersProgramlariDictSubmit = new Dictionary<int, DersProgrami>();
			if (tumDersProgramiIdsSubmit.Any())
			{
				var tumDersProgramlariList = await _context.DersProgramlari
					.Where(d => tumDersProgramiIdsSubmit.Contains(d.Id))
					.ToListAsync();
				tumDersProgramlariDictSubmit = tumDersProgramlariList.ToDictionary(d => d.Id, d => d);
			}

			// Helper function for Grade parsing
			double? HarfNotuToPuanlocal(string harfNotu)
			{
				if (string.IsNullOrEmpty(harfNotu)) return null;
				switch (harfNotu.ToUpper())
				{
					case "AA": return 4.0;
					case "BA": return 3.5;
					case "BB": return 3.0;
					case "CB": return 2.5;
					case "CC": return 2.0;
					case "DC": return 1.5;
					case "DD": return 1.0;
					case "FD": return 0.5;
					case "FF": return 0.0;
					default: return null;
				}
			}

			// Dönem tekrar kontrolü
			var donemTekrarGerekli = CheckDonemTekrar(user.Id);
			var caprazaKaldiMi = CheckCaprazaKalma(user.Id);
			
			// Çapraza kalma kontrolü
			if (caprazaKaldiMi)
			{
				// Çapraza kalan öğrenciler kendi sınıfının derslerini alamaz
				// Sadece bir önceki sınıfın FF derslerini alabilirler
				var caprazaSecilenIds = (selectedDersIds ?? new List<int>())
					.Concat(selectedAlttanDersIds ?? new List<int>())
					.Concat(selectedUsttenDersIds ?? new List<int>())
					.Distinct()
					.ToList();

				if (caprazaSecilenIds.Any())
				{
					var caprazaSecilenDersler = await _context.DersProgramlari
						.Where(d => caprazaSecilenIds.Contains(d.Id))
						.ToListAsync();

					// Kendi sınıfının derslerini seçmiş mi kontrol et
					var kendiSinifDersleri = caprazaSecilenDersler
						.Where(d => d.Sinif == user.Sinif && d.Donem == hedefDonem)
						.ToList();

					if (kendiSinifDersleri.Any())
					{
						var yanlisDersler = string.Join(", ", kendiSinifDersleri.Select(d => d.DersAdi));
						TempData["Error"] = $"Çapraza kaldığınız için kendi sınıfınızın ({user.Sinif}) derslerini alamazsınız. Sadece bir önceki sınıfın FF derslerini alabilirsiniz. Seçilen yanlış dersler: {yanlisDersler}";
						// Seçilen dersleri koruyarak DersAlma sayfasına yönlendir
						TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
						TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
						TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
						return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
					}
				}
			}
			// Sınıf tekrarı yapan öğrenciler kendi döneminden ders alabilir (Kullanıcı Talebi)
			/*
			// Aynı sınıfta iki dönem üst üste 2 altında → Sınıf tekrarı
			else if (donemTekrarGerekli)
			{
				// Dönem tekrarına kalan öğrenciler kendi döneminden ders alamaz
				// Sadece önceki dönemlerden (alttan) ders alabilirler
				var tumSecilenIdsDonemTekrar = (selectedDersIds ?? new List<int>())
					.Concat(selectedAlttanDersIds ?? new List<int>())
					.Concat(selectedUsttenDersIds ?? new List<int>())
					.Distinct()
					.ToList();

				if (tumSecilenIdsDonemTekrar.Any())
				{
					var secilenDerslerDonemTekrar = await _context.DersProgramlari
						.Where(d => tumSecilenIdsDonemTekrar.Contains(d.Id))
						.ToListAsync();

					// Kendi döneminden ders seçilmiş mi kontrol et (alttan dersler hariç)
					var kendiDonemDersleri = secilenDerslerDonemTekrar
						.Where(d => d.Donem == hedefDonem && !(selectedAlttanDersIds ?? new List<int>()).Contains(d.Id))
						.ToList();

					if (kendiDonemDersleri.Any())
					{
						var yanlisDersler = string.Join(", ", kendiDonemDersleri.Select(d => d.DersAdi));
						var donemAdi = hedefDonem == 1 ? "Güz" : "Bahar";
						TempData["Error"] = $"Sınıf tekrarı yapmanız gerektiği için kendi döneminizden ({donemAdi}) ders alamazsınız. Sadece önceki dönemlerden (alttan) ders alabilirsiniz. Seçilen yanlış dersler: {yanlisDersler}";
						// Seçilen dersleri koruyarak DersAlma sayfasına yönlendir
						TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
						TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
						TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
						return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
					}
				}
			}
			*/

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
			var sinifNumarasi = ParseSinif(user.Sinif);
			var zorunluSecmeliSayisi = sinifNumarasi >= 3 ? 3 : 0;

			// AGNO ve alttan ders kontrolü
			var agno = CalculateAGNO(user.Id);
			var tumAlttanDersler = await GetAlttanDersler(user.Id);
			
			// ÖNEMLİ: Eğer öğrenci FF aldığı dersi daha sonra verip geçtiyse (Not > 1.0), bu ders artık ALTTAN ders değildir.
			// Alttan dersler listesinden çıkarılmalıdır.
			// tumKayitlarSubmit ve tumDersProgramlariDictSubmit yukarıda çekilmişti
			tumAlttanDersler = tumAlttanDersler.Where(ff => {
				// Dictionary'den ders adını bul (DersProgrami null olabilir mi? Include eklenmişti ama check lazım)
				// GetAlttanDersler metodunda Include(DersProgrami) var.
				if (ff.DersProgrami == null) return true; // Güvenlik için
				
				var dersAdi = ff.DersProgrami.DersAdi;
				
				// Bu dersin tüm kayıtlarına bak
				var enYuksekNot = tumKayitlarSubmit
					.Where(k => tumDersProgramlariDictSubmit.ContainsKey(k.DersProgramiId) && 
							   tumDersProgramlariDictSubmit[k.DersProgramiId].DersAdi == dersAdi)
					.Select(k => HarfNotuToPuanlocal(k.HarfNotu))
					.Where(p => p.HasValue)
					.Select(p => p.Value)
					.DefaultIfEmpty(-1)
					.Max();
				
				// Eğer en yüksek not 1.0'dan büyükse (DD'den yüksekse, yani DC ve üzeri), bu ders geçilmiştir.
				if (enYuksekNot > 1.0)
				{
					return false;
				}
				
				return true;
			}).ToList();
			
			// FF derslerin ders programı bilgilerini getir
			var alttanDersProgramiIds = tumAlttanDersler.Select(k => k.DersProgramiId).Distinct().ToList();
			var alttanDersProgramlari = await _context.DersProgramlari
				.Where(d => alttanDersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var alttanDersMap = alttanDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// Sadece hedef döneme ait FF dersleri kontrol et
			// FF dersin orijinal dönemi (ders programındaki Donem) ile aktif dönem (hedefDonem) eşleşmeli
			// ÖNEMLİ: FF dersin kayıt yılı ve dönemi ile hedef yıl ve dönem aynıysa gözükmemeli
			// Bir sonraki akademik yılın aynı döneminde gözükmeli
			var hedefDonemAlttanDersler = tumAlttanDersler
				.Where(k => alttanDersMap.ContainsKey(k.DersProgramiId) && 
				           alttanDersMap[k.DersProgramiId].Donem == hedefDonem &&
				           // ÖNEMLİ: Sınıf tekrarı yapan öğrenciler için kendi sınıfındaki dersler "Alttan" sayılmaz
				           ParseSinif(alttanDersMap[k.DersProgramiId].Sinif) < sinifNumarasi &&
				           !(k.AkademikYil == hedefYil && k.Donem == hedefDonem)) // FF dersin kayıt yılı ve dönemi hedef yıl ve dönemle aynıysa gözükmemeli
				.ToList();

			// Alttan ders kontrolü: Eğer hedef döneme ait alttan ders varsa, önce onları almalı
			if (hedefDonemAlttanDersler.Any() && selectedAlttanDersIds.Count == 0)
			{
				var donemAd = hedefDonem == 1 ? "Güz" : "Bahar";
				TempData["Error"] = $"Bu dönem ({donemAd}) için alttan dersleriniz bulunmaktadır. Önce alttan derslerinizi seçmelisiniz.";
				// Seçilen dersleri koruyarak DersAlma sayfasına yönlendir
				TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
				TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
				TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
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
			// ÖNEMLİ: 1. sınıf öğrencileri hiçbir şartta üstten ders alamaz
			// Alttan dersi olan hiç kimse üstten ders alamaz (sadece hedef dönem değil, tüm alttan dersler kontrol edilir)
			// sinifNumarasi zaten yukarıda tanımlı (satır 1353)
			// 1. sınıf öğrencileri üstten ders alamaz, 2. sınıf ve üzeri AGNO >= 2.50 ve alttan ders yoksa üstten ders alabilir
			var usttenDersAlabilir = sinifNumarasi > 1 && agno >= 2.50 && !tumAlttanDersler.Any(); // Tüm alttan dersler kontrol edilir
			// Helper method: Seçilen dersleri TempData'ya ekle (tüm hata durumlarında kullanılacak)
			void SaveSelectedDersIds()
			{
				TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
				TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
				TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
			}

			if (selectedUsttenDersIds.Any() && !usttenDersAlabilir)
			{
				if (sinifNumarasi == 1)
				{
					TempData["Error"] = "1. sınıf öğrencileri üstten ders alamaz. Üstten ders alma 1. sınıf bittikten sonra mümkündür.";
				}
				else if (tumAlttanDersler.Any())
				{
					TempData["Error"] = "Alttan dersiniz bulunduğu için üstten ders alamazsınız. Önce alttan derslerinizi tamamlamalısınız.";
				}
				else
				{
					TempData["Error"] = "Üstten ders alabilmek için AGNO'nuzun 2.50'nin üstünde olması gerekir.";
				}
				SaveSelectedDersIds();
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}

			// Seçilen dersleri getir
			var tumSecilenIds = selectedDersIds.Concat(selectedAlttanDersIds).Concat(selectedUsttenDersIds).Distinct().ToList();
			var secilenDersler = await _context.DersProgramlari
				.Where(d => tumSecilenIds.Contains(d.Id))
				.ToListAsync();

			// ÖNEMLİ: Öğrenci sadece kendi sınıfının derslerini seçebilmeli (üstten dersler hariç)
			// Normal dersler ve alttan dersler öğrencinin sınıfına ait olmalı
			var yanlisSinifDersleri = secilenDersler
				.Where(d => !selectedUsttenDersIds.Contains(d.Id) && // Üstten dersler hariç
				           d.Sinif != user.Sinif) // Öğrencinin sınıfına ait olmayan dersler
				.ToList();

			if (yanlisSinifDersleri.Any())
			{
				var yanlisDersler = string.Join(", ", yanlisSinifDersleri.Select(d => $"{d.DersAdi} ({d.Sinif})"));
				TempData["Error"] = $"Sadece kendi sınıfınızın ({user.Sinif}) derslerini seçebilirsiniz. Yanlış sınıf dersleri: {yanlisDersler}";
				// Seçilen dersleri koruyarak DersAlma sayfasına yönlendir
				TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
				TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
				TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}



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

			// Eski dummy dersleri filtrele ve duplicate'leri kaldır
			// ÖNEMLİ: Dönem kontrolünü bir kez daha yap (ekstra güvenlik için)
			// ÖNEMLİ: Ders adına göre dönem kontrolü yap (Fizik I -> Güz, Fizik II -> Bahar)
			zorunluDersler = zorunluDersler
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
				           // ÖNEMLİ: "Otomata Teorisi" kesinlikle Güz döneminde filtrelenmeli
				           !(hedefDonem == 1 && d.DersAdi.Equals("Otomata Teorisi", StringComparison.OrdinalIgnoreCase)) &&
				           // ÖNEMLİ: Ders adına göre dönem kontrolü - bu kontrol veritabanındaki Donem değerinden önce gelir
				           // Çünkü veritabanında yanlış Donem değeri olabilir
				           IsDersDonemeUygun(d.DersAdi, hedefDonem) &&
				           // Dönem kontrolü - ders adına göre belirlenen dönem ile hedef dönem eşleşmeli
				           d.Donem == hedefDonem)
				.Where(d => {
					// DC ve üzeri (DD'den yüksek) not alınan dersleri filtrele
					// Kullanıcı talebi: "DD ve altı (FF, DD) olan dersleri tekrar olarak almalı, üst notlar (DC, CC...) geçmiş olarak kabul edilmeli"
					var enYuksekNot = tumKayitlarSubmit
						.Where(k => tumDersProgramlariDictSubmit.ContainsKey(k.DersProgramiId) && 
								   tumDersProgramlariDictSubmit[k.DersProgramiId].DersAdi == d.DersAdi)
						.Select(k => HarfNotuToPuanlocal(k.HarfNotu))
						.Where(p => p.HasValue)
						.Select(p => p.Value)
						.DefaultIfEmpty(-1)
						.Max();

					if (enYuksekNot > 1.0)
					{
						return false; // Alınmış ve DC(1.5) veya üzeri ile geçilmiş
					}
					return true;
				})

				.Where(d => {
					// DC ve üzeri (DD'den yüksek) not alınan dersleri filtrele
					// Kullanıcı talebi: "DD ve altı (FF, DD) olan dersleri tekrar olarak almalı, üst notlar (DC, CC...) geçmiş olarak kabul edilmeli"
					var enYuksekNot = tumKayitlarSubmit
						.Where(k => tumDersProgramlariDictSubmit.ContainsKey(k.DersProgramiId) && 
								   tumDersProgramlariDictSubmit[k.DersProgramiId].DersAdi == d.DersAdi)
						.Select(k => HarfNotuToPuanlocal(k.HarfNotu))
						.Where(p => p.HasValue)
						.Select(p => p.Value)
						.DefaultIfEmpty(-1)
						.Max();

					if (enYuksekNot > 1.0)
					{
						return false; // Alınmış ve DC(1.5) veya üzeri ile geçilmiş
					}
					return true;
				})

				.GroupBy(d => d.DersAdi)
				.Select(g => g.First()) // Aynı ders adından sadece birini al
				.ToList();

			// ÖNEMLİ: Sınıf tekrarı yapan ve 1. sınıftan büyük olan öğrenciler (örn: 2. Sınıf)
			// Kendi dönemlerinin (2. sınıf) zorunlu derslerini ALAMAZLAR.
			// Bu yüzden doğrulama listesinden (zorunluDersler) bu dersleri çıkarıyoruz.
			if (donemTekrarGerekli && sinifNumarasi > 1)
			{
				zorunluDersler.Clear();
			}



			// Seçilen derslerde de duplicate kontrolü yap
			var secilenDerslerUnique = secilenDersler
				.GroupBy(d => d.DersAdi)
				.Select(g => g.First())
				.ToList();

			var secilenZorunluDersler = secilenDerslerUnique.Where(d => zorunluDersler.Any(z => z.DersAdi == d.DersAdi)).ToList();

			if (secilenZorunluDersler.Count != zorunluDersler.Count)
			{
				var secilmeyenZorunluDersler = zorunluDersler.Where(z => !secilenDerslerUnique.Any(s => s.DersAdi == z.DersAdi)).Select(z => z.DersAdi).ToList();
				TempData["Error"] = $"Tüm zorunlu dersleri seçmelisiniz. Seçilmeyen zorunlu dersler: {string.Join(", ", secilmeyenZorunluDersler)}";
				// Seçilen dersleri koruyarak DersAlma sayfasına yönlendir
				SaveSelectedDersIds();
				return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}

			var toplamKredi = secilenDersler.Sum(d => d.Kredi);
			
			// Normal derslerin kredisi (alttan ve üstten dersler hariç)
			var normalDersler = secilenDersler
				.Where(d => !selectedAlttanDersIds.Contains(d.Id) && !selectedUsttenDersIds.Contains(d.Id))
				.ToList();
			var normalDerslerKredi = normalDersler.Sum(d => d.Kredi);
			
			// Zorunlu derslerin kredisi
			var zorunluDerslerKredi = secilenZorunluDersler.Sum(d => d.Kredi);
			
			// Seçmeli derslerin kredisi (normal dersler içinde seçmeli olanlar)
			var secmeliDersler = normalDersler.Where(d => d.IsSecmeli).ToList();
			var secmeliDerslerKredi = secmeliDersler.Sum(d => d.Kredi);

			// Seçmeli ders kotası kontrolü ve aynı gruptan iki ders seçilmemesi kontrolü
			var secmeliDersGruplari = secmeliDersler
				.Where(d => d.SecmeliGrupId.HasValue)
				.GroupBy(d => d.SecmeliGrupId.Value)
				.ToList();

			// Her grup için kontrol yap
			foreach (var grup in secmeliDersGruplari)
			{
				var grupDersleri = grup.ToList();
				var secilenGrupDersleri = grupDersleri.Where(d => selectedDersIds.Contains(d.Id)).ToList();

				// Aynı gruptan iki ders seçilmişse hata ver
				if (secilenGrupDersleri.Count > 1)
				{
					var dersIsimleri = string.Join(", ", secilenGrupDersleri.Select(d => d.DersAdi));
					TempData["Error"] = $"Aynı seçmeli ders grubundan sadece bir ders seçebilirsiniz. Seçilen dersler: {dersIsimleri}";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}

				// Seçilen ders için kota kontrolü
				if (secilenGrupDersleri.Count == 1)
				{
					var secilenDers = secilenGrupDersleri.First();
					var mevcutKayitSayisi = await _context.OgrenciDersKayitlari
						.Where(k => k.DersProgramiId == secilenDers.Id && 
						           k.AkademikYil == hedefYil && 
						           k.Donem == hedefDonem)
						.CountAsync();

					// Eğer öğrenci zaten bu derse kayıtlıysa, mevcut kayıt sayısına dahil etme
					var ogrencininMevcutKaydi = await _context.OgrenciDersKayitlari
						.FirstOrDefaultAsync(k => k.StudentId == user.Id && 
						                          k.DersProgramiId == secilenDers.Id && 
						                          k.AkademikYil == hedefYil && 
						                          k.Donem == hedefDonem);

					if (ogrencininMevcutKaydi == null)
					{
						// Öğrenci bu derse kayıtlı değilse, kontenjan kontrolü yap
						if (mevcutKayitSayisi >= secilenDers.Kontenjan)
						{
							TempData["Error"] = $"{secilenDers.DersAdi} dersi için kontenjan dolmuştur. (Mevcut: {mevcutKayitSayisi}/{secilenDers.Kontenjan})";
							SaveSelectedDersIds();
							return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
						}
					}
				}
			}

			// Gruplanmamış seçmeli dersler için de kota kontrolü (eski sistem için geriye dönük uyumluluk)
			var gruplanmamisSecmeliDersler = secmeliDersler.Where(d => !d.SecmeliGrupId.HasValue).ToList();
			foreach (var ders in gruplanmamisSecmeliDersler)
			{
				var mevcutKayitSayisi = await _context.OgrenciDersKayitlari
					.Where(k => k.DersProgramiId == ders.Id && 
					           k.AkademikYil == hedefYil && 
					           k.Donem == hedefDonem)
					.CountAsync();

				var ogrencininMevcutKaydi = await _context.OgrenciDersKayitlari
					.FirstOrDefaultAsync(k => k.StudentId == user.Id && 
					                          k.DersProgramiId == ders.Id && 
					                          k.AkademikYil == hedefYil && 
					                          k.Donem == hedefDonem);

				if (ogrencininMevcutKaydi == null)
				{
					if (mevcutKayitSayisi >= ders.Kontenjan)
					{
						TempData["Error"] = $"{ders.DersAdi} dersi için kontenjan dolmuştur. (Mevcut: {mevcutKayitSayisi}/{ders.Kontenjan})";
						SaveSelectedDersIds();
						return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
					}
				}
			}

			// 30 kredi zorunluluğu kaldırıldı
			// 1. ve 2. sınıf için: Sadece zorunlu dersler = 30 kredi
			/*
			if (sinifNumarasi == 1 || sinifNumarasi == 2)
			{
				if (zorunluDerslerKredi != 30)
				{
					TempData["Error"] = $"{sinifNumarasi}. sınıf öğrencileri için zorunlu derslerin toplam kredisi 30 olmalıdır. Şu an: {zorunluDerslerKredi} kredi.";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}
			// 3. ve 4. sınıf için: Zorunlu + seçmeli = 30 kredi
			else if (sinifNumarasi == 3 || sinifNumarasi == 4)
			{
				if (normalDerslerKredi != 30)
				{
					TempData["Error"] = $"{sinifNumarasi}. sınıf öğrencileri için zorunlu + seçmeli derslerin toplam kredisi 30 olmalıdır. Şu an: {normalDerslerKredi} kredi (Zorunlu: {zorunluDerslerKredi}, Seçmeli: {secmeliDerslerKredi}).";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}
			*/

			// MADDE 15/1: AGNO < 2.50 ise max 40 Kredi, AGNO >= 2.50 ise max 45 Kredi
			if (usttenDersAlabilir)
			{
				// AGNO >= 2.50: Max 45 Kredi
				if (toplamKredi > 45)
				{
					TempData["Error"] = $"AGNO'nuz 2.50 ve üzeri olduğu için üstten ders alabilirsiniz, ancak toplam kredi 45'i geçemez. Şu an: {toplamKredi}.";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}
			else
			{
				// AGNO < 2.50: Max 40 Kredi
				if (toplamKredi > 40)
				{
					TempData["Error"] = $"AGNO'nuz 2.50'nin altında olduğu için toplam kredi 40'ı geçemez. Şu an: {toplamKredi}.";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}

			// Normal dönem için 30 kredi kontrolü kaldırıldı (Kullanıcı talebi)
			/*
			// Not: Yukarıdaki sınıf bazlı kontroller zaten bu kontrolü yapıyor, bu genel kontrol sadece ekstra güvenlik için
			if (!selectedUsttenDersIds.Any() && !selectedAlttanDersIds.Any())
			{
				if (sinifNumarasi == 1 || sinifNumarasi == 2)
				{
					if (zorunluDerslerKredi != 30)
					{
						TempData["Error"] = $"{sinifNumarasi}. sınıf öğrencileri için zorunlu derslerin toplam kredisi 30 olmalıdır. Şu an: {zorunluDerslerKredi} kredi.";
						SaveSelectedDersIds();
						return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
					}
				}
				else if (sinifNumarasi == 3 || sinifNumarasi == 4)
				{
					if (normalDerslerKredi != 30)
					{
						TempData["Error"] = $"{sinifNumarasi}. sınıf öğrencileri için zorunlu + seçmeli derslerin toplam kredisi 30 olmalıdır. Şu an: {normalDerslerKredi} kredi.";
						SaveSelectedDersIds();
						return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
					}
				}
			}
			*/

			var secmeliAdet = secilenDersler.Count(d => d.IsSecmeli && selectedDersIds.Contains(d.Id));
			if (zorunluSecmeliSayisi > 0 && secmeliAdet != zorunluSecmeliSayisi)
			{
				TempData["Error"] = $"3. ve 4. sınıf öğrencileri dönemde tam {zorunluSecmeliSayisi} seçmeli ders seçmelidir. Şu an: {secmeliAdet}.";
				SaveSelectedDersIds();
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
				SaveSelectedDersIds();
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

			// Başarılı kayıt sonrasında TempData'dan seçim bilgilerini temizle (böylece mevcut kayıtlar gösterilsin)
			TempData.Remove("SelectedDersIds");
			TempData.Remove("SelectedAlttanDersIds");
			TempData.Remove("SelectedUsttenDersIds");
			
			TempData["Success"] = "Ders seçiminiz tamamlandı.";
			return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
		}

		// Ders adına göre dönem kontrolü (Fizik I -> Güz, Fizik II -> Bahar)
		private static bool IsDersDonemeUygun(string dersAdi, int hedefDonem)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return false;
			
			var dersAdiTrimmed = dersAdi.Trim();
			
			// ÖNEMLİ: "Otomata Teorisi" kesinlikle sadece Bahar döneminde olmalı
			// Bu kontrol en başta yapılmalı, diğer kontrollerden önce
			if (dersAdiTrimmed.Equals("Otomata Teorisi", StringComparison.OrdinalIgnoreCase))
			{
				return hedefDonem == 2; // Sadece Bahar dönemi için true
			}
			
			// Genel kural: "II" ile biten dersler Bahar, "I" ile biten dersler Güz
			// ÖNEMLİ: Önce "II" kontrolü yapılmalı (çünkü "II" içinde "I" de var)
			if (dersAdiTrimmed.EndsWith("II", StringComparison.OrdinalIgnoreCase))
			{
				return hedefDonem == 2; // Bahar dönemi
			}
			
			if (dersAdiTrimmed.EndsWith("I", StringComparison.OrdinalIgnoreCase))
			{
				return hedefDonem == 1; // Güz dönemi
			}
			
			// Özel durumlar: "I" veya "II" ile bitmeyen dersler
			// 1. Sınıf Güz dersleri
			var guzDersleri1Sinif = new[] 
			{ 
				"Kimya", "Bilgisayar Mühendisliğine Giriş", "Programlamaya Giriş", "Bilişim Teknolojilerine Giriş"
			};
			
			// 1. Sınıf Bahar dersleri
			var baharDersleri1Sinif = new[] 
			{ 
				"Ayrık Matematik", "Lineer Cebir", "Nesneye Yönelik Programlama"
			};
			
			// 2. Sınıf Güz dersleri
			var guzDersleri2Sinif = new[] 
			{ 
				"Diferansiyel Denklemler", "Sayısal Tasarım", "Veri Yapıları ve Algoritmalar", 
				"Görsel Programlama", "Programlama Dilleri"
			};
			
			// 2. Sınıf Bahar dersleri
			var baharDersleri2Sinif = new[] 
			{ 
				"Olasılık ve İstatistik", "Bilgisayar Organizasyonu ve Tasarımı", "Otomata Teorisi", 
				"Web Programlama", "Elektronik Devreler", "Sinyaller ve Sistemler"
			};
			
			// 3. Sınıf Güz dersleri
			var guzDersleri3Sinif = new[] 
			{ 
				"İşletim Sistemleri", "Yazılım Mühendisliği", "Mikrodenetleyiciler", 
				"Veri Tabanı Yönetim Sistemleri"
			};
			
			// 3. Sınıf Bahar dersleri
			var baharDersleri3Sinif = new[] 
			{ 
				"Algoritmaların Tasarımı ve Analizi", "Bilgisayar Ağları", 
				"Paralel Programlamaya Giriş", "Kontrol Sistemleri"
			};
			
			// 4. Sınıf Güz dersleri
			var guzDersleri4Sinif = new[] 
			{ 
				"Mobil Programlama", "Bilgisayar Grafiği", "Mühendislik Ekonomisine Giriş"
			};
			
			// Tüm Güz dersleri birleştir
			var tumGuzDersleri = guzDersleri1Sinif
				.Concat(guzDersleri2Sinif)
				.Concat(guzDersleri3Sinif)
				.Concat(guzDersleri4Sinif)
				.ToArray();
			
			// Tüm Bahar dersleri birleştir
			var tumBaharDersleri = baharDersleri1Sinif
				.Concat(baharDersleri2Sinif)
				.Concat(baharDersleri3Sinif)
				.ToArray();
			
			// Güz dönemi kontrolü
			if (hedefDonem == 1)
			{
				return tumGuzDersleri.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase));
			}
			
			// Bahar dönemi kontrolü
			if (hedefDonem == 2)
			{
				return tumBaharDersleri.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase));
			}
			
			// Geçersiz dönem veya ders bulunamadı
			return false;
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

			// Öğrenci bilgilerini hazırla
			// Email'den öğrenci numarasını çıkar
			var ogrenciNo = "Tanımlı Değil";
			if (!string.IsNullOrEmpty(user.Email))
			{
				var emailParts = user.Email.Split('@');
				if (emailParts.Length > 0)
				{
					var username = emailParts[0];
					if (username.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase))
					{
						var numara = username.Substring(7);
						if (string.IsNullOrEmpty(numara))
						{
							ogrenciNo = "0001";
						}
						else
						{
							ogrenciNo = numara.PadLeft(4, '0');
						}
					}
					else
					{
						ogrenciNo = username;
					}
				}
			}

			// Ad ve Soyad'ı veritabanından al (ApplicationUser'dan)
			var ad = user.Ad ?? "Tanımlı Değil";
			var soyad = user.Soyad ?? "Tanımlı Değil";

			// Başlangıç yılını öğrencinin sınıfına ve sistem tarihine göre hesapla
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();
			var sinif = user.Sinif ?? "1. Sınıf";
			
			// Sınıf string'ini sayıya çevir (1. Sınıf -> 1, 2. Sınıf -> 2, vb.)
			var sinifNumarasi = 1; // Varsayılan
			if (!string.IsNullOrWhiteSpace(sinif))
			{
				var match = System.Text.RegularExpressions.Regex.Match(sinif, @"(\d+)");
				if (match.Success && int.TryParse(match.Groups[1].Value, out var numara))
				{
					sinifNumarasi = numara;
				}
			}
			
			// Başlangıç yılı = Aktif akademik yıl - (Sınıf numarası - 1)
			// Örnek: Sistem 2020 gösteriyor, öğrenci 1. sınıf -> 2020 - (1-1) = 2020
			// Örnek: Sistem 2020 gösteriyor, öğrenci 2. sınıf -> 2020 - (2-1) = 2019
			var baslangicYili = aktifYil - (sinifNumarasi - 1);

			// Aktif AGNO hesapla
			var aktifAGNO = CalculateAGNO(user.Id);

			// Tüm ders kayıtlarını getir (harf notu olanlar + vize/final notu olanlar)
			// ÖNEMLİ: Hem harf notu olan hem de vize/final notu olan tüm kayıtları göster
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           ((!string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G") ||
				            (k.VizeNot.HasValue || k.FinalNot.HasValue)))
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

			// Öğrenci bilgilerini ViewBag'e ekle
			ViewBag.OgrenciNo = ogrenciNo;
			ViewBag.Ad = ad;
			ViewBag.Soyad = soyad;
			ViewBag.Bolum = user.Bolum ?? "Bilgisayar Mühendisliği";
			ViewBag.Sinif = user.Sinif ?? "Tanımlı Değil";
			ViewBag.BaslangicYili = baslangicYili;
			ViewBag.AktifAGNO = aktifAGNO;
			ViewBag.Email = user.Email;
			ViewBag.Mezun = user.Mezun;
			ViewBag.MezuniyetTarihi = user.MezuniyetTarihi;

			ViewBag.TumKayitlar = tumKayitlar;
			ViewBag.DersMap = dersMap;
			ViewBag.DonemGruplari = donemGruplari;
			ViewBag.GenelAGNO = genelAGNO;
			ViewBag.DonemAGNOLari = donemAGNOLari;
			ViewBag.User = user;

			return View();
		}

		// Aktif dönemi getiren helper method (sistem tarihine göre)
		protected async Task<(int AkademikYil, int Donem)> GetAktifDonemAsync()
		{
			return await _sistemTarihiService.GetAktifDonemAsync();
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

			// Ders programı bilgilerini getir (tüm DersProgramlari tablosunu çek, eşleşmeyenler için de kullanılabilir)
			var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToList();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// ÖNEMLİ: DersProgramiId eşleşmeyen kayıtlar için, tüm DersProgramlari tablosunda aynı ID'ye sahip dersleri ara
			// Eğer bulunamazsa, kayıttaki kredi bilgisini kullan ve DersProgramiId'yi ders adı olarak kullan (geçici çözüm)
			var sonKayitlar = new List<OgrenciDersKaydi>();

			// DersProgramiId eşleşen kayıtları ders adına göre grupla
			var eslesenKayitlar = tumKayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.ToList();

			if (eslesenKayitlar.Any())
			{
				var dersAdiGruplari = eslesenKayitlar
					.GroupBy(k => dersMap[k.DersProgramiId].DersAdi)
					.ToList();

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
			}

			// DersProgramiId eşleşmeyen kayıtları da dahil et (her birini ayrı bir ders olarak kabul et)
			// ÖNEMLİ: Bu kayıtlar için ders adını bulamadığımız için, her kaydı ayrı bir ders olarak işle
			// Ancak aynı DersProgramiId'ye sahip kayıtları grupla (eğer DersProgrami silinmişse bile)
			var eslesmeyenKayitlar = tumKayitlar
				.Where(k => !dersMap.ContainsKey(k.DersProgramiId))
				.ToList();

			if (eslesmeyenKayitlar.Any())
			{
				// Eşleşmeyen kayıtları DersProgramiId'ye göre grupla (aynı ID'ye sahip kayıtlar aynı ders olabilir)
				var eslesmeyenGruplari = eslesmeyenKayitlar
					.GroupBy(k => k.DersProgramiId)
					.ToList();

				foreach (var grup in eslesmeyenGruplari)
				{
					// En son alınan dersi bul
					var enSonKayit = grup
						.OrderByDescending(k => k.AkademikYil)
						.ThenByDescending(k => k.Donem)
						.ThenByDescending(k => k.KayitTarihi)
						.First();

					sonKayitlar.Add(enSonKayit);
				}
			}

			// AGNO hesapla: (Kredi × Harf notu katsayısı) toplamı / Toplam Kredi (MADDE 28 - Kredi ile)
			double toplamPuan = 0.0;
			int toplamKredi = 0;

			foreach (var kayit in sonKayitlar)
			{
				var harfNotuPuan = HarfNotuToPuan(kayit.HarfNotu);
				if (harfNotuPuan.HasValue)
				{
					// Kredi bilgisini önce kayıttan al, yoksa DersProgrami'den al
					var kredi = kayit.Kredi > 0 ? kayit.Kredi : (dersMap.ContainsKey(kayit.DersProgramiId) ? dersMap[kayit.DersProgramiId].Kredi : 0);
					if (kredi > 0)
					{
						toplamPuan += harfNotuPuan.Value * kredi;
						toplamKredi += kredi;
					}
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
				.Include(k => k.DersProgrami)
				.Where(k => k.StudentId == studentId && k.HarfNotu == "FF")
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ToListAsync();
		}

		// Çapraza kalma kontrolü
		// Son 2 dönem farklı sınıflarda ve her ikisinde de AGNO < 2.00 ise çapraza kalır
		private bool CheckCaprazaKalma(string studentId)
		{
			var donemTekrarGerekli = CheckDonemTekrar(studentId);
			if (!donemTekrarGerekli)
				return false;

			var sonIkiDonemSiniflari = GetSonIkiDonemSiniflari(studentId);
			if (sonIkiDonemSiniflari.Count != 2)
				return false;

			var sonDonemSinifi = sonIkiDonemSiniflari[0];
			var oncekiDonemSinifi = sonIkiDonemSiniflari[1];

			// Farklı sınıflarda iki dönem üst üste 2 altında → Çapraza kalır
			return !string.IsNullOrEmpty(sonDonemSinifi) && 
			       !string.IsNullOrEmpty(oncekiDonemSinifi) && 
			       sonDonemSinifi != oncekiDonemSinifi;
		}

		// Son 2 dönemin sınıf bilgilerini getir
		private List<string?> GetSonIkiDonemSiniflari(string studentId)
		{
			var tumKayitlar = _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
				.ToList();

			if (tumKayitlar.Count < 2)
			{
				return new List<string?>();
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
				return new List<string?>();
			}

			var sonIkiDonemSiniflari = new List<string?>();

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

				// Bu dönemde öğrencinin hangi sınıfta olduğunu belirle
				// En çok aldığı derslerin sınıfına bakarak belirle
				var sinifSayilari = new Dictionary<string, int>();
				foreach (var kayit in sonKayitlar)
				{
					if (dersMap.ContainsKey(kayit.DersProgramiId))
					{
						var dersSinifi = dersMap[kayit.DersProgramiId].Sinif;
						if (!string.IsNullOrEmpty(dersSinifi))
						{
							if (!sinifSayilari.ContainsKey(dersSinifi))
								sinifSayilari[dersSinifi] = 0;
							sinifSayilari[dersSinifi]++;
						}
					}
				}

				// En çok ders alınan sınıfı bul
				var donemSinifi = sinifSayilari.Any() 
					? sinifSayilari.OrderByDescending(s => s.Value).First().Key 
					: null;
				
				sonIkiDonemSiniflari.Add(donemSinifi);
			}

			return sonIkiDonemSiniflari;
		}

		// Son 2 dönemin AGNO'sunu kontrol et (MADDE 29: Başarısızlık durumu)
		// En son AGNO ve bir önceki AGNO < 2.00 ise başarısız duruma düşer
		private bool CheckDonemTekrar(string studentId)
		{
			// Tüm kayıtları getir (harf notu olanlar)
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

			// Dönemlere göre grupla (sadece hangi dönemlerde harf notu girildiğini bulmak için)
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

			// Son 2 dönemdeki kümülatif AGNO'ları hesapla
			// Her dönem sonunda, o döneme kadar olan TÜM derslerden AGNO hesaplanır
			var sonIkiDonemKumulatifAGNO = new List<double>();

			for (int i = 0; i < Math.Min(2, donemGruplari.Count); i++)
			{
				var donem = donemGruplari[i];
				var donemTarihi = new { donem.Key.AkademikYil, donem.Key.Donem };
				
				// Bu döneme kadar olan TÜM kayıtları al (kümülatif)
				var buDonemeKadarKayitlar = tumKayitlar
					.Where(k => dersMap.ContainsKey(k.DersProgramiId))
					.Where(k => 
						k.AkademikYil < donemTarihi.AkademikYil || 
						(k.AkademikYil == donemTarihi.AkademikYil && k.Donem <= donemTarihi.Donem))
					.ToList();

				// Aynı ders için tekrar alınanları filtrele (en son not geçerli)
				var dersAdiGruplari = buDonemeKadarKayitlar
					.GroupBy(k => dersMap[k.DersProgramiId].DersAdi)
					.ToList();

				var sonKayitlar = dersAdiGruplari
					.Select(g => g.OrderByDescending(k => k.AkademikYil)
						.ThenByDescending(k => k.Donem)
						.ThenByDescending(k => k.KayitTarihi)
						.First())
					.ToList();

				// Kümülatif AGNO hesapla (bu döneme kadar olan tüm derslerden)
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

				var kumulatifAGNO = toplamKredi > 0 ? Math.Round(toplamPuan / toplamKredi, 2, MidpointRounding.AwayFromZero) : 0.0;
				sonIkiDonemKumulatifAGNO.Add(kumulatifAGNO);
			}

			// MADDE 29: Son iki dönemdeki kümülatif AGNO'ların ikisi de < 2.00 ise başarısız
			if (sonIkiDonemKumulatifAGNO.Count == 2)
			{
				return sonIkiDonemKumulatifAGNO[0] < 2.00 && sonIkiDonemKumulatifAGNO[1] < 2.00;
			}

			return false;
		}

		// Ders kayıt zamanı kontrolü
		// Admin ders kayıt zamanını aktif ettiğinde (Aktif = true) ve sistem tarihi ders alma zamanı içindeyse öğrenciler ders seçebilir
		private async Task<bool> IsDersKayitZamaniAktif(int akademikYil, int donem)
		{
			var kayitZamani = await _context.DersKayitZamanlari
				.FirstOrDefaultAsync(d => d.AkademikYil == akademikYil && d.Donem == donem && d.Aktif);

			// Eğer aktif bir kayıt zamanı yoksa false döndür
			if (kayitZamani == null)
			{
				return false;
			}

			// Sistem tarihini al
			var simdikiTarih = await _sistemTarihiService.GetSistemTarihiAsync();

			// Sistem tarihi başlangıç ve bitiş tarihleri arasında mı kontrol et
			// Tarih karşılaştırması için sadece tarih kısmını kullan (saat bilgisi olmadan)
			var simdikiTarihSadeceTarih = simdikiTarih.Date;
			var baslangicTarihi = kayitZamani.BaslangicTarihi.Date;
			var bitisTarihi = kayitZamani.BitisTarihi.Date;

			// Sistem tarihi başlangıç tarihinden sonra veya eşit ve bitiş tarihinden önce veya eşit olmalı
			return simdikiTarihSadeceTarih >= baslangicTarihi && simdikiTarihSadeceTarih <= bitisTarihi;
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

		// Ders kredilerini güncelle (tüm sınıflar için doğru krediler)
		private async Task EnsureDefaultKredilerAsync()
		{
			var map = DefaultKrediHaritasi();
			var siniflar = map.Keys.ToList();

			var dersler = await _context.DersProgramlari
				.Where(d => siniflar.Contains(d.Sinif))
				.ToListAsync();

			var updated = false;
			var dersKrediMap = new Dictionary<int, int>(); // DersProgramiId -> YeniKredi

			foreach (var ders in dersler)
			{
				if (map.TryGetValue(ders.Sinif, out var dersMap) &&
					dersMap.TryGetValue(ders.DersAdi, out var defaultKredi) &&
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

		// Kredi haritası (AdminController ile aynı)
		private Dictionary<string, Dictionary<string, int>> DefaultKrediHaritasi()
		{
			return new Dictionary<string, Dictionary<string, int>>
			{
				["1. Sınıf"] = new Dictionary<string, int>
				{
					// 1. Yarıyıl (Güz) - Toplam: 30 kredi
					["Yabancı Dil I"] = 2,
					["Matematik I"] = 6,
					["Fizik I"] = 6,
					["Kimya"] = 6,
					["Bilgisayar Mühendisliğine Giriş"] = 2,
					["Programlamaya Giriş"] = 6,
					["Bilişim Teknolojilerine Giriş"] = 2,
					// 2. Yarıyıl (Bahar) - Toplam: 30 kredi
					["Yabancı Dil II"] = 2,
					["Matematik II"] = 6,
					["Fizik II"] = 6,
					["Ayrık Matematik"] = 5,
					["Lineer Cebir"] = 5,
					["Nesneye Yönelik Programlama"] = 6
				},
				["2. Sınıf"] = new Dictionary<string, int>
				{
					// 3. Yarıyıl (Güz) - Toplam: 30 kredi
					["Türk Dili I"] = 2,
					["Atatürk İlkeleri ve İnkılap Tarihi I"] = 2,
					["Diferansiyel Denklemler"] = 5,
					["Sayısal Tasarım"] = 6,
					["Veri Yapıları ve Algoritmalar"] = 5,
					["Görsel Programlama"] = 5,
					["Programlama Dilleri"] = 5,
					// 4. Yarıyıl (Bahar) - Toplam: 30 kredi
					["Türk Dili II"] = 2,
					["Atatürk İlkeleri ve İnkılap Tarihi II"] = 2,
					["Olasılık ve İstatistik"] = 4,
					["Bilgisayar Organizasyonu ve Tasarımı"] = 5,
					["Otomata Teorisi"] = 4,
					["Web Programlama"] = 4,
					["Elektronik Devreler"] = 5,
					["Sinyaller ve Sistemler"] = 4
				},
				["3. Sınıf"] = new Dictionary<string, int>
				{
					// 5. Yarıyıl (Güz) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					["İşletim Sistemleri"] = 5,
					["Yazılım Mühendisliği"] = 5,
					["Mikrodenetleyiciler"] = 6,
					["Veri Tabanı Yönetim Sistemleri"] = 5,
					// 5. Yarıyıl (Güz) - Seçmeli
					["Seçmeli Ders I"] = 3,
					["Seçmeli Ders II"] = 3,
					["Üniversite Seçmeli Ders I"] = 3,
					// 6. Yarıyıl (Bahar) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					["Algoritmaların Tasarımı ve Analizi"] = 5,
					["Bilgisayar Ağları"] = 6,
					["Paralel Programlamaya Giriş"] = 5,
					["Kontrol Sistemleri"] = 5,
					// 6. Yarıyıl (Bahar) - Seçmeli
					["Seçmeli Ders III"] = 3,
					["Seçmeli Ders IV"] = 3,
					["Üniversite Seçmeli Ders II"] = 3
				},
				["4. Sınıf"] = new Dictionary<string, int>
				{
					// 7. Yarıyıl (Güz) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					["İş Sağlığı ve Güvenliği I"] = 2,
					["Seçmeli Tasarım I"] = 5,
					["Mobil Programlama"] = 6,
					["Bilgisayar Grafiği"] = 5,
					["Mühendislik Ekonomisine Giriş"] = 3,
					// 7. Yarıyıl (Güz) - Seçmeli
					["Seçmeli Ders V"] = 3,
					["Seçmeli Ders VI"] = 3,
					["Üniversite Seçmeli Ders III"] = 3
				}
			};
		}

		// Geçerli dönem değeri belirleme metodu (tüm sınıflar için)
		// Öncelik sırası:
		// 1. OgrenciDersKaydi.Donem (öğrencinin hangi dönemde aldığı - en doğrusu)
		// 2. DersProgrami.Donem (dersin hangi dönemde olduğu)
		// 3. Ders adına göre tahmin (son çare)
		private int GetValidDonem(int ogrenciDonem, int dersProgramiDonem, string dersAdi)
		{
			// 1. Öncelik: OgrenciDersKaydi.Donem
			if (ogrenciDonem == 1 || ogrenciDonem == 2)
				return ogrenciDonem;

			// 2. İkinci öncelik: DersProgrami.Donem
			if (dersProgramiDonem == 1 || dersProgramiDonem == 2)
				return dersProgramiDonem;

			// 3. Son çare: Ders adına göre tahmin
			return GetDonemFromDersAdi(dersAdi);
		}

		// Ders adına göre dönem belirleme metodu
		// "I" ile biten dersler Güz (Donem=1), "II" ile biten dersler Bahar (Donem=2)
		// Diğer dersler için ders adına göre mapping
		private int GetDonemFromDersAdi(string dersAdi, int sinifNumarasi = 0, int dersIndex = -1)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return 1; // Varsayılan Güz

			var dersAdiTrimmed = dersAdi.Trim();

			// "II" ile biten dersler Bahar dönemi (önce "II" kontrolü, sonra "I" kontrolü)
			if (dersAdiTrimmed.EndsWith("II", StringComparison.OrdinalIgnoreCase))
				return 2; // Bahar

			// "I" ile biten dersler Güz dönemi
			if (dersAdiTrimmed.EndsWith("I", StringComparison.OrdinalIgnoreCase))
				return 1; // Güz

			// Özel durumlar: Bazı dersler sadece belirli dönemlerde olabilir
			// 1. Sınıf Güz dersleri (1. Yarıyıl)
			var guzDersleri1Sinif = new[] { "Bilgisayar Mühendisliğine Giriş", "Programlamaya Giriş", "Bilişim Teknolojilerine Giriş", "Kimya" };
			if (sinifNumarasi == 1 && guzDersleri1Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 1; // Güz

			// 1. Sınıf Bahar dersleri (2. Yarıyıl)
			var baharDersleri1Sinif = new[] { "Lineer Cebir", "Ayrık Matematik", "Nesneye Yönelik Programlama" };
			if (sinifNumarasi == 1 && baharDersleri1Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 2; // Bahar

			// 2. Sınıf Güz dersleri (3. Yarıyıl)
			var guzDersleri2Sinif = new[] { "Diferansiyel Denklemler", "Sayısal Tasarım", "Veri Yapıları ve Algoritmalar", "Görsel Programlama", "Programlama Dilleri" };
			if (sinifNumarasi == 2 && guzDersleri2Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 1; // Güz

			// 2. Sınıf Bahar dersleri (4. Yarıyıl)
			var baharDersleri2Sinif = new[] { "Olasılık ve İstatistik", "Bilgisayar Organizasyonu ve Tasarım", "Otomata Teorisi", "Web Programlama", "Elektronik Devreler", "Sinyaller ve Sistemler" };
			if (sinifNumarasi == 2 && baharDersleri2Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 2; // Bahar

			// 3. sınıf Güz dersleri (5. Yarıyıl)
			var guzDersleri3Sinif = new[] { "İşletim Sistemleri", "Yazılım Mühendisliği", "Mikrodenetleyiciler", "Veri Tabanı Yönetim Sistemleri", "Seçmeli Ders I", "Seçmeli Ders II", "Üniversite Seçmeli Ders I" };
			if (sinifNumarasi == 3 && guzDersleri3Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 1; // Güz

			// 3. sınıf Bahar dersleri (6. Yarıyıl)
			var baharDersleri3Sinif = new[] { "Algoritmaların Tasarımı ve Analizi", "Bilgisayar Ağları", "Paralel Programlamaya Giriş", "Kontrol Sistemleri", "Seçmeli Ders III", "Seçmeli Ders IV", "Üniversite Seçmeli Ders II", "Seçmeli Ders 3", "Seçmeli Ders 4", "Üniversite Seçmeli Ders 2" };
			if (sinifNumarasi == 3 && baharDersleri3Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 2; // Bahar

			// 4. sınıf Güz dersleri (7. Yarıyıl)
			var guzDersleri4Sinif = new[] { "İş Sağlığı ve Güvenliği I", "İş Sağlığı ve Güvenliği", "Seçmeli Tasarım I", "Mobil Programlama", "Bilgisayar Grafiği", "Mühendislik Ekonomisine Giriş", "Seçmeli Ders V", "Seçmeli Ders VI", "Üniversite Seçmeli Ders III", "Seçmeli Ders 5", "Seçmeli Ders 6", "Üniversite Seçmeli Ders 3" };
			if (sinifNumarasi == 4 && guzDersleri4Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.Contains(d, StringComparison.OrdinalIgnoreCase)))
				return 1; // Güz

			// 4. sınıf için fallback: İlk yarı dersler Güz, ikinci yarı dersler Bahar
			// 4. sınıf: İlk 8 ders Güz (7. Yarıyıl - indeks 0-7), son 7 ders Bahar (8. Yarıyıl - indeks 8-14)
			if (sinifNumarasi == 4 && dersIndex >= 0)
			{
				return dersIndex < 8 ? 1 : 2; // İlk 8 ders Güz, son 7 ders Bahar
			}

			// Varsayılan: Güz dönemi
			return 1;
		}

		// Müfredat panelindeki ders listesini döndüren helper method
		private Dictionary<string, HashSet<string>> GetMufredatDersleri()
		{
			var mufredat = new Dictionary<string, List<string>>
			{
				["1. Sınıf"] = new List<string>
				{
					// 1. Yarıyıl (Güz)
					"Yabancı Dil I", "Matematik I", "Fizik I", "Kimya",
					"Bilgisayar Mühendisliğine Giriş", "Programlamaya Giriş", "Bilişim Teknolojilerine Giriş",
					// 2. Yarıyıl (Bahar)
					"Yabancı Dil II", "Matematik II", "Fizik II", "Ayrık Matematik",
					"Lineer Cebir", "Nesneye Yönelik Programlama"
				},
				["2. Sınıf"] = new List<string>
				{
					// 3. Yarıyıl (Güz)
					"Türk Dili I", "Atatürk İlkeleri ve İnkılap Tarihi I", "Diferansiyel Denklemler",
					"Sayısal Tasarım", "Veri Yapıları ve Algoritmalar", "Görsel Programlama", "Programlama Dilleri",
					// 4. Yarıyıl (Bahar)
					"Türk Dili II", "Atatürk İlkeleri ve İnkılap Tarihi II", "Olasılık ve İstatistik",
					"Bilgisayar Organizasyonu ve Tasarımı", "Otomata Teorisi", "Web Programlama",
					"Elektronik Devreler", "Sinyaller ve Sistemler"
				},
				["3. Sınıf"] = new List<string>
				{
					// 5. Yarıyıl (Güz) - Zorunlu
					"İşletim Sistemleri", "Yazılım Mühendisliği", "Mikrodenetleyiciler", "Veri Tabanı Yönetim Sistemleri",
					// 5. Yarıyıl (Güz) - Seçmeli
					"Seçmeli Ders I", "Seçmeli Ders II", "Üniversite Seçmeli Ders I",
					// 6. Yarıyıl (Bahar) - Zorunlu
					"Algoritmaların Tasarımı ve Analizi", "Bilgisayar Ağları", "Paralel Programlamaya Giriş", "Kontrol Sistemleri",
					// 6. Yarıyıl (Bahar) - Seçmeli
					"Seçmeli Ders III", "Seçmeli Ders IV", "Üniversite Seçmeli Ders II"
				},
				["4. Sınıf"] = new List<string>
				{
					// 7. Yarıyıl (Güz) - Zorunlu
					"İş Sağlığı ve Güvenliği I", "Seçmeli Tasarım I", "Mobil Programlama",
					"Bilgisayar Grafiği", "Mühendislik Ekonomisine Giriş",
					// 7. Yarıyıl (Güz) - Seçmeli
					"Seçmeli Ders V", "Seçmeli Ders VI", "Üniversite Seçmeli Ders III"
				}
			};

			// HashSet'e çevir (daha hızlı lookup için)
			return mufredat.ToDictionary(
				kvp => kvp.Key,
				kvp => new HashSet<string>(kvp.Value, StringComparer.OrdinalIgnoreCase)
			);
		}

		// Seçmeli dersleri otomatik oluştur (3. ve 4. sınıf için)
		private async Task EnsureSecmeliDerslerForOgrenciAsync(string sinif, int akademikYil, int donem)
		{
			try
			{
				// Tanımlı seçmeli ders isimlerini al
				var secmeliDersIsimleri = GetSecmeliDersIsimleriForOgrenci(sinif, donem);
				if (!secmeliDersIsimleri.Any())
					return;

				var tanimliSecmeliDersIsimleri = secmeliDersIsimleri
					.SelectMany(g => g)
					.ToHashSet(StringComparer.OrdinalIgnoreCase);

				// Mevcut seçmeli dersleri kontrol et
				var mevcutSecmeliDersler = await _context.DersProgramlari
					.Where(d => d.Sinif == sinif && d.Donem == donem && d.IsSecmeli &&
					           tanimliSecmeliDersIsimleri.Contains(d.DersAdi))
					.ToListAsync();

				// Tüm tanımlı seçmeli dersler mevcut mu kontrol et
				var mevcutDersIsimleri = mevcutSecmeliDersler
					.Select(d => d.DersAdi)
					.ToHashSet(StringComparer.OrdinalIgnoreCase);

				var eksikDersler = tanimliSecmeliDersIsimleri
					.Where(d => !mevcutDersIsimleri.Contains(d))
					.ToList();

				// Eksik dersler varsa oluştur
				if (eksikDersler.Any())
				{
					// Sınıf mevcudunu hesapla
					var sinifMevcudu = await _context.Users
						.Where(u => u.Sinif == sinif && u.Bolum == "Bilgisayar Mühendisliği")
						.CountAsync();
					
					// Öğrenci yoksa kontenjan 0 (belirlenmedi)
					int dersBasiKota = sinifMevcudu > 0 
						? (int)Math.Ceiling(sinifMevcudu / 6.0) 
						: 0;

					// Öğretmen kontrolü
					var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
					if (!ogretmenler.Any())
						return; // Öğretmen yoksa atla

					var varsayilanOgretmen = ogretmenler.First();

					// Eksik dersleri oluştur
					for (int grupIndex = 0; grupIndex < secmeliDersIsimleri.Count; grupIndex++)
					{
						var grup = secmeliDersIsimleri[grupIndex];
						var grupId = grupIndex + 1;
						
						// Grup ID'sini belirle (aynı gruptaki mevcut dersler varsa onların grup ID'sini kullan)
						var mevcutGrupDersleri = mevcutSecmeliDersler
							.Where(d => grup.Contains(d.DersAdi))
							.ToList();

						if (mevcutGrupDersleri.Any())
						{
							grupId = mevcutGrupDersleri.First().SecmeliGrupId ?? grupId;
						}
						
						foreach (var dersAdi in grup)
						{
							// Bu ders zaten var mı kontrol et
							if (mevcutDersIsimleri.Contains(dersAdi))
								continue;

							var yeniDers = new DersProgrami
							{
								Bolum = "Bilgisayar Mühendisliği",
								Sinif = sinif,
								Donem = donem,
								DersAdi = dersAdi,
								OgretmenId = varsayilanOgretmen.Id,
								Kredi = 3,
								IsSecmeli = true,
								Kontenjan = dersBasiKota,
								SecmeliGrupId = grupId,
								Gun = "",
								Saat = ""
							};

							_context.DersProgramlari.Add(yeniDers);
						}
					}

					await _context.SaveChangesAsync();
				}
			}
			catch (Exception)
			{
				// Hata olsa bile devam et, uygulama çalışmaya devam etsin
			}
		}

		// Sınıf ve döneme göre seçmeli ders isimlerini döndür (Her dönem 3 grup, her grupta 2 ders)
		private List<List<string>> GetSecmeliDersIsimleriForOgrenci(string sinif, int donem)
		{
			// 3. Sınıf Güz (1. dönem) - 3 grup, her grupta 2 ders
			if (sinif == "3. Sınıf" && donem == 1)
			{
				return new List<List<string>>
				{
					new List<string> { "Zeki Sistemlere Giriş", "Kablosuz Ağlar" },
					new List<string> { "Yapay Zeka", "Güvenlik Sistemleri" },
					new List<string> { "Bilgisayar Grafikleri", "Yazılım Mimarisi" }
				};
			}

			// 3. Sınıf Bahar (2. dönem) - 3 grup, her grupta 2 ders
			if (sinif == "3. Sınıf" && donem == 2)
			{
				return new List<List<string>>
				{
					new List<string> { "Makine Öğrenmesi", "Mobil Uygulama Geliştirme" },
					new List<string> { "Bulut Bilişim", "Yazılım Testi" },
					new List<string> { "Veri Madenciliği", "Web Güvenliği" }
				};
			}

			// 4. Sınıf Güz (1. dönem) - 3 grup, her grupta 2 ders
			if (sinif == "4. Sınıf" && donem == 1)
			{
				return new List<List<string>>
				{
					new List<string> { "Derin Öğrenme", "Siber Güvenlik" },
					new List<string> { "Büyük Veri Analizi", "IoT Sistemleri" },
					new List<string> { "Dağıtık Sistemler", "Yazılım Proje Yönetimi" }
				};
			}

			// 4. Sınıf Bahar (2. dönem) - 3 grup, her grupta 2 ders
			if (sinif == "4. Sınıf" && donem == 2)
			{
				return new List<List<string>>
				{
					new List<string> { "Blockchain Teknolojileri", "Robotik Sistemler" },
					new List<string> { "Veri Bilimi", "Nesnelerin İnterneti" },
					new List<string> { "Yapay Zeka Uygulamaları", "Bilgi Güvenliği" }
				};
			}

			return new List<List<string>>();
		}
	}
}


