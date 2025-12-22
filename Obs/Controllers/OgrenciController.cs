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
				// ÖNEMLİ: Sınıf tekrarı kontrolü - Eğer öğrenci sınıf tekrarı yapıyorsa, sınıfını bir önceki sınıfa düşür
				var donemTekrarGerekliKontrol = CheckDonemTekrar(user.Id);
				if (donemTekrarGerekliKontrol)
				{
					var sonIkiDonemBilgileri = GetSonIkiDonemSiniflari(user.Id);
					if (sonIkiDonemBilgileri != null && sonIkiDonemBilgileri.Count == 2)
					{
						var oncekiSinifBilgisi = sonIkiDonemBilgileri[1]; // Bir önceki dönemin sınıfı
						if (!string.IsNullOrEmpty(oncekiSinifBilgisi))
						{
							// Sınıf tekrarı yapan öğrenci için sınıfını bir önceki sınıfa düşür
							if (user.Sinif != oncekiSinifBilgisi)
							{
								user.Sinif = oncekiSinifBilgisi;
								try
								{
									await _userManager.UpdateAsync(user);
									await _context.SaveChangesAsync();
								}
								catch { }
							}
						}
					}
				}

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

			// Öğrencinin kayıt olduğu TÜM dersleri getir (tüm dönemler, alttan ve üstten dersler dahil)
			// ÖNEMLİ: Tüm dönemlerdeki dersleri göster (sadece aktif dönem değil)
			// ÖNEMLİ: Donem değeri 1 (Güz) veya 2 (Bahar) olmalı, yanlış değerleri filtrele
			var kayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           (k.Donem == 1 || k.Donem == 2)) // Tüm dönemlerdeki dersler
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ThenBy(k => k.DersProgramiId)
				.ToListAsync();

			// Ders programı bilgilerini getir (tüm dönemler için)
			var dersProgramiIds = kayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id)) // Tüm dönemlerdeki dersler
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
			// ÖNEMLİ: Tüm dönemlerdeki dersleri göster (alttan ve üstten dersler dahil)
			var gruplanmisKayitlar = kayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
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
			// ÖNEMLİ: Tüm dönemlerdeki dersleri göster (alttan ve üstten dersler dahil)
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
					IsAlttan = k.IsAlttan,
					IsUstten = k.IsUstten,
					HarfNotu = k.HarfNotu ?? "-" // Harf notunu ekle
				})
				.ToList() // Önce belleğe çek (Regex için)
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
				           (d.Donem == 1 || d.Donem == 2) &&
				           // Temel Elektronik dersini hiçbir öğrencide gösterme
				           !d.DersAdi.Equals("Temel Elektronik", StringComparison.OrdinalIgnoreCase))
				.Select(d => new
				{
					d.DersAdi,
					d.Kredi,
					d.OgretmenEmail,
					d.AkademikYil,
					d.Donem,
					DonemAd = d.Donem == 1 ? "Güz" : "Bahar",
					d.IsSecmeli,
					d.IsAlttan,
					d.IsUstten,
					d.HarfNotu
				})
				.OrderByDescending(d => d.AkademikYil)
				.ThenByDescending(d => d.Donem)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Aynı ders adı + dönem kombinasyonu için sadece birini al (zaten gruplama yapıldı ama yine de kontrol)
			// ÖNEMLİ: Tüm dönemlerdeki dersleri göster
			var derslerimFiltreli = derslerim
				.GroupBy(d => new { d.AkademikYil, d.Donem, d.DersAdi })
				.Select(g => g.OrderByDescending(d => d.HarfNotu != "-").First()) // Harf notu olanı öncelikli
				.ToList();

			// Dersleri akademik yıl ve döneme göre grupla
			// ÖNEMLİ: Tüm dönemlerdeki dersleri göster (alttan ve üstten dersler dahil)
			var derslerGrup = derslerimFiltreli
				.Where(d => d.Donem == 1 || d.Donem == 2) // Sadece geçerli dönem değerleri (ekstra güvenlik)
				.GroupBy(d => new { d.AkademikYil, d.Donem, d.DonemAd })
				.OrderByDescending(g => g.Key.AkademikYil)
				.ThenByDescending(g => g.Key.Donem)
				.Select(g => new
				{
					AkademikYil = g.Key.AkademikYil,
					Donem = g.Key.Donem,
					DonemAd = g.Key.DonemAd,
					Dersler = g.ToList(), // Tüm dersler (alttan ve üstten dahil)
					ToplamKredi = g.Sum(d => d.Kredi) // Bu gruptaki derslerin kredilerini topla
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
			// ÖNEMLİ: Tüm ders programı ID'lerini al (aktif dönem kontrolü yapmadan)
			// Çünkü öğrenci seçtiği tüm derslerin görünmesi gerekiyor (not girilmiş olsun ya da olmasın)
			var tumDersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => tumDersProgramiIds.Contains(d.Id)) // Aktif dönem kontrolü kaldırıldı - tüm dersleri göster
				.ToListAsync();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Öğrenci bazında gruplama yap - aynı ders adına sahip birden fazla kayıt varsa, tek bir kayıt seç
			// Öncelik: 1) Öğretmenin not girdiği kayıt (VizeNot veya FinalNot dolu), 2) En son kayıt tarihi, 3) En yüksek ID
			// ÖNEMLİ: Ders programı bilgisi olmayan kayıtları da göster (ders adını kayıttan al)
			var kayitlar = tumKayitlar
				.GroupBy(k => {
					// Ders adını bul - önce ders programından, yoksa kayıttan
					if (dersMap.ContainsKey(k.DersProgramiId))
					{
						return dersMap[k.DersProgramiId].DersAdi;
					}
					// Ders programı bilgisi yoksa, ders programı ID'sini kullan (geçici çözüm)
					return $"Ders ID: {k.DersProgramiId}";
				})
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
			// ÖNEMLİ: Öğrencinin seçtiği TÜM dersleri göster (not girilmiş olsun ya da olmasın)
			// Ders programı dönem kontrolü kaldırıldı - öğrenci hangi dersi seçtiyse o görünsün
			var notlar = kayitlar
				.Select(k => new
				{
					DersAdi = dersMap.ContainsKey(k.DersProgramiId) ? dersMap[k.DersProgramiId].DersAdi : "Bilinmeyen Ders",
					DersProgramiId = k.DersProgramiId,
					DersDonem = dersMap.ContainsKey(k.DersProgramiId) ? dersMap[k.DersProgramiId].Donem : k.Donem, // Ders programı yoksa kayıttan al
					AkademikYil = k.AkademikYil,
					Donem = k.Donem == 1 ? "Güz" : "Bahar",
					VizeNot = k.VizeNot,
					FinalNot = k.FinalNot,
					ButNot = k.ButNot, // Bütünleme notu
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
				           !n.DersAdi.StartsWith("Ders ID:") && // Geçici ders ID'lerini filtrele
				           // Temel Elektronik dersini 1. sınıf 1. dönem için filtrele
				           !(n.DersAdi.Equals("Temel Elektronik", StringComparison.OrdinalIgnoreCase) && sinifNumarasi == 1 && aktifDonem == 1))
				           // ÖNEMLİ: Ders programı dönem kontrolü ve IsDersDonemeUygun kontrolü kaldırıldı
				           // Öğrenci hangi dersi seçtiyse o görünsün (not girilmiş olsun ya da olmasın)
				.Select(n => new
				{
					DersAdi = n.DersAdi,
					DersProgramiId = n.DersProgramiId,
					AkademikYil = n.AkademikYil,
					Donem = n.Donem,
					VizeNot = n.VizeNot,
					FinalNot = n.FinalNot,
					ButNot = n.ButNot, // Bütünleme notu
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
			// ÖNEMLİ: Alttan ve üstten dersler de dahil edilmeli
			var ogrenciKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonem)
				.ToListAsync();

			// Öğrencinin kayıtlı olduğu tüm ders programı ID'lerini al (alttan, üstten, normal hepsi)
			var dersProgramiIds = ogrenciKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();

			// ÖNEMLİ: Sınav tarihlerini ders adına göre bul (ID'ye güvenme)
			// Çünkü admin aynı ders için farklı ID'lere sahip kayıtlara sınav tarihi eklemiş olabilir
			// ÖNEMLİ: Alttan ve üstten dersler farklı dönemlerden olabilir, bu yüzden dönem kontrolü yapmadan tüm ders programlarını al
			var ogrenciDersAdlari = dersProgramlari.Select(d => d.DersAdi).Distinct().ToList();
			var ogrenciDersSiniflari = dersProgramlari.Select(d => d.Sinif).Distinct().ToList();
			
			// Üstten dersler için üst sınıfın sınıf adını da ekle
			var ustSinifAdi = "";
			if (user.Sinif == "1. Sınıf") ustSinifAdi = "2. Sınıf";
			else if (user.Sinif == "2. Sınıf") ustSinifAdi = "3. Sınıf";
			else if (user.Sinif == "3. Sınıf") ustSinifAdi = "4. Sınıf";
			
			if (!string.IsNullOrEmpty(ustSinifAdi) && !ogrenciDersSiniflari.Contains(ustSinifAdi))
			{
				ogrenciDersSiniflari.Add(ustSinifAdi);
			}
			
			// Öğrencinin aldığı her ders adı için, o ders adına sahip tüm ders programı ID'lerini bul
			// ÖNEMLİ: Alttan ve üstten dersler için dönem kontrolü yapmadan tüm ders programlarını al
			var dersAdiToIdsMap = new Dictionary<string, List<int>>();
			var tumIlgiliDersProgramiIds = new List<int>();
			
			// Seçmeli dersler için grup ID'lerine göre mapping oluştur
			// ÖNEMLİ: Öğrencinin sınıfındaki tüm seçmeli dersleri al (dönem kontrolü yapmadan)
			var secmeliGrupIdToIdsMap = new Dictionary<int, List<int>>();
			var secmeliDerslerTum = await _context.DersProgramlari
				.Where(d => d.IsSecmeli == true && 
				           d.SecmeliGrupId.HasValue &&
				           d.Sinif == user.Sinif &&
				           d.Bolum == user.Bolum)
				.ToListAsync();
			
			// Ayrıca üst sınıfın seçmeli derslerini de ekle (üstten ders alan öğrenciler için)
			if (!string.IsNullOrEmpty(ustSinifAdi))
			{
				var ustSinifSecmeliDersler = await _context.DersProgramlari
					.Where(d => d.IsSecmeli == true && 
					           d.SecmeliGrupId.HasValue &&
					           d.Sinif == ustSinifAdi &&
					           d.Bolum == user.Bolum)
					.ToListAsync();
				secmeliDerslerTum.AddRange(ustSinifSecmeliDersler);
			}
			
			foreach (var secmeliDers in secmeliDerslerTum)
			{
				if (secmeliDers.SecmeliGrupId.HasValue)
				{
					var grupId = secmeliDers.SecmeliGrupId.Value;
					if (!secmeliGrupIdToIdsMap.ContainsKey(grupId))
					{
						secmeliGrupIdToIdsMap[grupId] = new List<int>();
					}
					secmeliGrupIdToIdsMap[grupId].Add(secmeliDers.Id);
				}
			}
			
			foreach (var dersAdi in ogrenciDersAdlari)
			{
				// ÖNEMLİ: Alttan ve üstten dersler farklı dönemlerden olabilir
				// Bu yüzden dönem kontrolü yapmadan, sadece ders adı, sınıf ve bölüm kontrolü yap
				// Üstten dersler için üst sınıfın ders programlarını da dahil et
				var buDersAdinaSahipIds = await _context.DersProgramlari
					.Where(d => d.DersAdi == dersAdi && 
					           ogrenciDersSiniflari.Contains(d.Sinif) &&
					           d.Bolum == user.Bolum)
					.Select(d => d.Id)
					.ToListAsync();
				dersAdiToIdsMap[dersAdi] = buDersAdinaSahipIds;
				tumIlgiliDersProgramiIds.AddRange(buDersAdinaSahipIds);
			}
			
			// ÖNEMLİ: Öğrencinin kayıtlı olduğu ders programı ID'lerini de ekle (alttan ve üstten dersler için)
			tumIlgiliDersProgramiIds.AddRange(dersProgramiIds);
			
			// Seçmeli dersler için: Öğrencinin aldığı seçmeli derslerin gruplarındaki tüm derslerin ID'lerini de ekle
			foreach (var ders in dersProgramlari.Where(d => d.IsSecmeli && d.SecmeliGrupId.HasValue))
			{
				var grupId = ders.SecmeliGrupId.Value;
				if (secmeliGrupIdToIdsMap.ContainsKey(grupId))
				{
					tumIlgiliDersProgramiIds.AddRange(secmeliGrupIdToIdsMap[grupId]);
				}
			}
			
			// Tüm ilgili ders programı ID'lerini distinct yap
			tumIlgiliDersProgramiIds = tumIlgiliDersProgramiIds.Distinct().ToList();

			// Bu dersler için sınav tarihlerini getir (tüm ilgili ID'ler için)
			// ÖNEMLİ: Seçmeli dersler için, admin farklı yıllardaki derslere de kaydedebilir
			// Bu yüzden sadece tumIlgiliDersProgramiIds'deki ID'leri değil, aynı grup ID'sine sahip
			// TÜM derslerin ID'lerini de kontrol etmeliyiz
			var tumSinavTarihleri = await _context.SinavTarihleri
				.Where(s => tumIlgiliDersProgramiIds.Contains(s.DersProgramiId))
				.ToListAsync();
			
			// Seçmeli dersler için: Aynı grup ID'sine sahip TÜM derslerin sınav tarihlerini de ekle
			// ÖNEMLİ: Admin farklı yıldaki veya farklı dönemdeki derslere kaydedebilir
			// Öğrencinin aldığı seçmeli derslerin grup ID'lerini al
			var secmeliDerslerinGrupIdleri = dersProgramlari
				.Where(d => d.IsSecmeli && d.SecmeliGrupId.HasValue)
				.Select(d => d.SecmeliGrupId.Value)
				.Distinct()
				.ToList();
			
			if (secmeliDerslerinGrupIdleri.Any())
			{
				// Aynı grup ID'sine sahip TÜM derslerin ID'lerini bul (tüm yıllar ve dönemler)
				// ÖNEMLİ: Admin farklı yıldaki derslere kaydedebilir, bu yüzden tüm dönemleri kontrol et
				var tumSecmeliDersIds = await _context.DersProgramlari
					.Where(d => d.IsSecmeli == true &&
					           d.SecmeliGrupId.HasValue &&
					           secmeliDerslerinGrupIdleri.Contains(d.SecmeliGrupId.Value) &&
					           d.Sinif == user.Sinif &&
					           d.Bolum == user.Bolum)
					.Select(d => d.Id)
					.ToListAsync();
				
				// Üst sınıfın seçmeli derslerini de ekle
				if (!string.IsNullOrEmpty(ustSinifAdi))
				{
					var ustSinifSecmeliDersIds = await _context.DersProgramlari
						.Where(d => d.IsSecmeli == true &&
						           d.SecmeliGrupId.HasValue &&
						           secmeliDerslerinGrupIdleri.Contains(d.SecmeliGrupId.Value) &&
						           d.Sinif == ustSinifAdi &&
						           d.Bolum == user.Bolum)
						.Select(d => d.Id)
						.ToListAsync();
					tumSecmeliDersIds.AddRange(ustSinifSecmeliDersIds);
				}
				
				// Bu ID'lere ait sınav tarihlerini de ekle
				var secmeliDersSinavTarihleri = await _context.SinavTarihleri
					.Where(s => tumSecmeliDersIds.Contains(s.DersProgramiId))
					.ToListAsync();
				
				// Mevcut sınav tarihlerine ekle (duplicate'leri önlemek için)
				var mevcutIds = tumSinavTarihleri.Select(s => s.Id).ToHashSet();
				foreach (var sinav in secmeliDersSinavTarihleri)
				{
					if (!mevcutIds.Contains(sinav.Id))
					{
						tumSinavTarihleri.Add(sinav);
					}
				}
				
			}

			// Müfredat kontrolü: Sadece müfredatta tanımlı dersleri göster
			var mufredatKrediHaritasi = DefaultKrediHaritasi();
			var mufredatDersleri = mufredatKrediHaritasi.ToDictionary(
				kvp => kvp.Key,
				kvp => new HashSet<string>(kvp.Value.Keys, StringComparer.OrdinalIgnoreCase)
			);

			// Öğrencinin hangi derslerde büte kaldığını kontrol et (FF notu veya bütünleme notu varsa)
			var buteKaldigiDersler = ogrenciKayitlari
				.Where(k => (k.HarfNotu == "FF" || k.ButNot.HasValue))
				.Select(k => k.DersProgramiId)
				.ToHashSet();
			
			// Bu ders programı ID'lerine göre ders adlarını bul
			var buteKaldigiDersAdlari = dersProgramlari
				.Where(d => buteKaldigiDersler.Contains(d.Id))
				.Select(d => d.DersAdi)
				.ToHashSet();

			// Ders bazında grupla (ders adına göre) - MÜFREDATTA TANIMLI DERSLERİ, ÜSTTEN DERSLERİ VE SEÇMELİ DERSLERİ GÖSTER
			// ÖNEMLİ: Alttan ve üstten dersler de dahil edilmeli (dönem kontrolü yapmadan)
			// ÖNEMLİ: Ders adına göre dönem kontrolü yap (Fizik I -> Güz, Fizik II -> Bahar)
			// ÖNEMLİ: Üstten dersler için müfredat kontrolünü kaldır (üst sınıfın müfredatında olabilir)
			// ÖNEMLİ: Seçmeli dersler için müfredat kontrolünü atla (seçmeli dersler gerçek ders isimleriyle saklanıyor)
			var gruplanmisDersler = dersProgramlari
				.Where(d => {
					// Seçmeli dersler için müfredat kontrolünü atla
					if (d.IsSecmeli)
						return true;
					
					// Öğrencinin kendi sınıfının müfredatında mı kontrol et
					if (mufredatDersleri.ContainsKey(d.Sinif) && mufredatDersleri[d.Sinif].Contains(d.DersAdi))
						return true;
					
					// Üstten ders ise (üst sınıfın müfredatında olabilir)
					if (!string.IsNullOrEmpty(ustSinifAdi) && d.Sinif == ustSinifAdi)
					{
						// Üst sınıfın müfredatında mı kontrol et
						if (mufredatDersleri.ContainsKey(ustSinifAdi) && mufredatDersleri[ustSinifAdi].Contains(d.DersAdi))
							return true;
					}
					
					return false;
				})
				.GroupBy(d => d.DersAdi)
				.ToList();
			
			// Tüm ders programlarını bir dictionary'ye al (ID'ye göre hızlı erişim için)
			var tumDersProgramlariDict = await _context.DersProgramlari
				.Where(d => tumIlgiliDersProgramiIds.Contains(d.Id))
				.ToDictionaryAsync(d => d.Id, d => d);
			
			var dersSinavTarihleri = new List<dynamic>();
			foreach (var g in gruplanmisDersler)
			{
				var ders = g.First();
				// Bu ders adına sahip tüm ders programı ID'lerini al
				var buDersAdinaSahipIds = dersAdiToIdsMap.ContainsKey(ders.DersAdi) 
					? dersAdiToIdsMap[ders.DersAdi] 
					: new List<int>();
				
				// Seçmeli dersler için: Seçmeli ders grubundaki tüm derslerin ID'lerini de ekle
				// ÖNEMLİ: Admin seçmeli ders grubu adına göre (ör: "Seçmeli Ders IV") sınav tarihi eklediğinde,
				// o gruptaki TÜM derslerin ID'lerine kaydediliyor. Bu yüzden öğrencinin aldığı dersin
				// grubundaki tüm derslerin ID'lerini kontrol etmeliyiz.
				if (ders.IsSecmeli && ders.SecmeliGrupId.HasValue)
				{
					var grupId = ders.SecmeliGrupId.Value;
					
					if (secmeliGrupIdToIdsMap.ContainsKey(grupId))
					{
						// Grubundaki tüm derslerin ID'lerini ekle
						var grupIds = secmeliGrupIdToIdsMap[grupId];
						buDersAdinaSahipIds = buDersAdinaSahipIds.Union(grupIds).Distinct().ToList();
					}
					else
					{
						// Eğer mapping'de yoksa, veritabanından direkt bul
						var grupDersleri = secmeliDerslerTum
							.Where(d => d.SecmeliGrupId == grupId)
							.Select(d => d.Id)
							.ToList();
						buDersAdinaSahipIds = buDersAdinaSahipIds.Union(grupDersleri).Distinct().ToList();
					}
					
					// ÖNEMLİ: "Seçmeli Ders IV" gibi grup adlarına sahip derslerin ID'lerini de ekle
					// Çünkü admin bu dersler için tarih eklemiş olabilir
					// Not: aktifYil ve aktifDonem zaten metodun başında tanımlı (444. satır)
					int? grupAdiGrupId = null;
					
					if (ders.Sinif == "3. Sınıf" && aktifDonem == 2)
					{
						if (grupId == 1)
							grupAdiGrupId = 1; // Seçmeli Ders III
						else if (grupId == 2)
							grupAdiGrupId = 2; // Seçmeli Ders IV
						else if (grupId == 3)
							grupAdiGrupId = 3; // Üniversite Seçmeli Ders II
					}
					else if (ders.Sinif == "3. Sınıf" && aktifDonem == 1)
					{
						if (grupId == 1)
							grupAdiGrupId = 1; // Seçmeli Ders I
						else if (grupId == 2)
							grupAdiGrupId = 2; // Seçmeli Ders II
						else if (grupId == 3)
							grupAdiGrupId = 3; // Seçmeli Ders III
					}
					
					if (grupAdiGrupId.HasValue)
					{
						// Grup adı derslerini bul (Seçmeli Ders IV gibi)
						var grupAdiDersIsimleri = new List<string>();
						if (ders.Sinif == "3. Sınıf" && aktifDonem == 2)
						{
							if (grupAdiGrupId == 1) grupAdiDersIsimleri.Add("Seçmeli Ders III");
							else if (grupAdiGrupId == 2) grupAdiDersIsimleri.Add("Seçmeli Ders IV");
							else if (grupAdiGrupId == 3) grupAdiDersIsimleri.Add("Üniversite Seçmeli Ders II");
						}
						else if (ders.Sinif == "3. Sınıf" && aktifDonem == 1)
						{
							if (grupAdiGrupId == 1) grupAdiDersIsimleri.Add("Seçmeli Ders I");
							else if (grupAdiGrupId == 2) grupAdiDersIsimleri.Add("Seçmeli Ders II");
							else if (grupAdiGrupId == 3) grupAdiDersIsimleri.Add("Seçmeli Ders III");
						}
						
						foreach (var grupAdi in grupAdiDersIsimleri)
						{
							var grupAdiDersleri = await _context.DersProgramlari
								.Where(d => d.IsSecmeli &&
								           d.DersAdi == grupAdi &&
								           d.Sinif == ders.Sinif &&
								           d.Bolum == ders.Bolum)
								.Select(d => d.Id)
								.ToListAsync();
							
							if (grupAdiDersleri.Any())
							{
								buDersAdinaSahipIds = buDersAdinaSahipIds.Union(grupAdiDersleri).Distinct().ToList();
							}
						}
					}
				}
				
				// Bu ID'lere sahip sınav tarihlerini bul
				var buDersSinavlari = tumSinavTarihleri
					.Where(s => buDersAdinaSahipIds.Contains(s.DersProgramiId))
					.ToList();
				
				// Öğrencinin bu derste büte kalıp kalmadığını kontrol et
				var buteKaldiMi = buteKaldigiDersAdlari.Contains(ders.DersAdi);
				
				dersSinavTarihleri.Add(new
				{
					DersAdi = ders.DersAdi,
					Kredi = ders.Kredi,
					VizeTarihi = buDersSinavlari.FirstOrDefault(s => s.SinavTipi == "Vize"),
					FinalTarihi = buDersSinavlari.FirstOrDefault(s => s.SinavTipi == "Final"),
					ButTarihi = buteKaldiMi ? buDersSinavlari.FirstOrDefault(s => s.SinavTipi == "Büt") : null, // Sadece büte kaldıysa göster
					ButeKaldiMi = buteKaldiMi // Bütünleme kolonunu göstermek için
				});
			}
			
			dersSinavTarihleri = dersSinavTarihleri.OrderBy(d => d.DersAdi).ToList();

			// Tüm sınavları tarih sırasına göre listele - SADECE MÜFREDATTA TANIMLI DERSLERİ GÖSTER
			// ÖNEMLİ: Sadece aktif döneme ait sınav tarihlerini göster
			var tumSinavlar = tumSinavTarihleri
				.Select(s => 
				{
					// Ders programı ID'sine göre ders adını bul
					var dersProgrami = tumDersProgramlariDict.ContainsKey(s.DersProgramiId) 
						? tumDersProgramlariDict[s.DersProgramiId] 
						: null;
					
					// Ders programı bulunamadıysa atla
					// ÖNEMLİ: Alttan ve üstten dersler farklı dönemlerden olabilir, bu yüzden dönem kontrolü yapmıyoruz
					if (dersProgrami == null)
						return null;
					
					var dersAdi = dersProgrami.DersAdi;
					var dersSinif = dersProgrami.Sinif;
					
					// Öğrencinin aldığı derslerden biri mi kontrol et
					if (!ogrenciDersAdlari.Contains(dersAdi))
						return null;
					
					// Seçmeli dersler için müfredat kontrolünü atla
					if (dersProgrami.IsSecmeli)
						return new
						{
							DersAdi = dersAdi,
							SinavTipi = s.SinavTipi,
							Tarih = s.Tarih,
							Saat = s.Saat,
							Salon = s.Salon,
							Aciklama = s.Aciklama
						};
					
					// Müfredat kontrolü: Bu ders müfredatta tanımlı mı?
					if (string.IsNullOrEmpty(dersSinif) || 
					    !mufredatDersleri.ContainsKey(dersSinif) || 
					    !mufredatDersleri[dersSinif].Contains(dersAdi))
						return null;
					
					// ÖNEMLİ: Alttan ve üstten dersler farklı dönemlerden olabilir
					// Bu yüzden dönem kontrolü yapmıyoruz - öğrencinin aktif dönemde kayıtlı olduğu tüm derslerin sınav tarihlerini gösteriyoruz
					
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
			ApplicationUser user = null;
			
			try
			{
			user = await _userManager.GetUserAsync(User);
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
				try
				{
					await _userManager.UpdateAsync(user);
				}
				catch { }
			}
			
			// ÖNEMLİ: Sınıf bilgisini öğrencinin ders kayıtlarına göre kontrol et ve güncelle
			// Eğer öğrenci 1. sınıf derslerini tamamlamışsa 2. sınıfa geçmiş olmalı
			if (string.IsNullOrWhiteSpace(user.Sinif))
			{
				user.Sinif = "1. Sınıf";
				try
				{
					await _userManager.UpdateAsync(user);
				}
				catch { }
			}
			else
			{
				// ÖNEMLİ: Sınıf belirleme mantığı - Transkripte göre belirlenmeli
				// Öğrencinin tamamladığı dönemlere göre sınıf belirlenmeli, sadece aldığı derslerin sınıfına göre değil
				// ÖNEMLİ: FF dersleri hariç, geçtiği derslerin akademik yıl ve dönemine bak
				var tumKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G" && k.HarfNotu != "FF")
					.ToListAsync();
				
				if (tumKayitlar.Any())
				{
					// Öğrencinin tamamladığı dönemleri bul (akademik yıl ve dönem kombinasyonu)
					var tamamlananDonemler = tumKayitlar
						.Select(k => new { k.AkademikYil, k.Donem })
						.Distinct()
						.OrderBy(d => d.AkademikYil)
						.ThenBy(d => d.Donem)
						.ToList();
					
					// Aktif dönem bilgisini al
					var (aktifYil, aktifDonem) = await GetAktifDonemAsync();
					
					// Öğrencinin başlangıç yılını bul (en eski kayıt)
					var ilkKayit = tumKayitlar.OrderBy(k => k.AkademikYil).ThenBy(k => k.Donem).First();
					var baslangicYili = ilkKayit.AkademikYil;
					// Eğer ilk kayıt Bahar dönemindeyse, başlangıç yılı bir önceki yıl olmalı (Güz'den başlamış olmalı)
					if (ilkKayit.Donem == 2)
					{
						baslangicYili = ilkKayit.AkademikYil - 1;
					}
					
					// Aktif döneme kadar tamamlanan dönem sayısını hesapla
					// Her dönem = 0.5 yıl, her yıl = 2 dönem
					var tamamlananDonemSayisi = 0;
					foreach (var tamamlananDonem in tamamlananDonemler)
					{
						// Aktif dönemden önceki dönemler sayılır
						if (tamamlananDonem.AkademikYil < aktifYil || (tamamlananDonem.AkademikYil == aktifYil && tamamlananDonem.Donem < aktifDonem))
							{
							tamamlananDonemSayisi++;
						}
					}
					
					// Sınıf = (Tamamlanan dönem sayısı / 2) + 1
					// Örnek: 0 dönem tamamlanmış -> 1. sınıf
					// Örnek: 2 dönem tamamlanmış (1 yıl) -> 2. sınıf
					// Örnek: 4 dönem tamamlanmış (2 yıl) -> 3. sınıf
					// Örnek: 6 dönem tamamlanmış (3 yıl) -> 4. sınıf
					var hesaplananSinifNumarasi = (tamamlananDonemSayisi / 2) + 1;
					if (hesaplananSinifNumarasi > 4) hesaplananSinifNumarasi = 4; // Maksimum 4. sınıf
					if (hesaplananSinifNumarasi < 1) hesaplananSinifNumarasi = 1; // Minimum 1. sınıf
					
					var hesaplananSinif = $"{hesaplananSinifNumarasi}. Sınıf";
					var mevcutSinifNumarasi = ParseSinif(user.Sinif);
					
					// ÖNEMLİ: Sınıf tekrarı kontrolü - Eğer öğrenci sınıf tekrarı yapıyorsa, sınıfını bir önceki sınıfa düşür
					var donemTekrarGerekliKontrol = CheckDonemTekrar(user.Id);
					string? oncekiSinifBilgisi = null;
					if (donemTekrarGerekliKontrol)
					{
						// Sınıf tekrarı yapan öğrenci için bir önceki sınıfın bilgilerini al
						var sonIkiDonemBilgileri = GetSonIkiDonemSiniflari(user.Id);
						if (sonIkiDonemBilgileri != null && sonIkiDonemBilgileri.Count == 2)
						{
							oncekiSinifBilgisi = sonIkiDonemBilgileri[1]; // Bir önceki dönemin sınıfı
							if (!string.IsNullOrEmpty(oncekiSinifBilgisi))
							{
								// Sınıf tekrarı yapan öğrenci için sınıfını bir önceki sınıfa düşür
								hesaplananSinif = oncekiSinifBilgisi;
								hesaplananSinifNumarasi = ParseSinif(oncekiSinifBilgisi);
							}
							else if (hesaplananSinifNumarasi > 1)
							{
								// Eğer bir önceki sınıf bilgisi alınamazsa, hesaplanan sınıftan bir düşür
								hesaplananSinifNumarasi = hesaplananSinifNumarasi - 1;
								hesaplananSinif = $"{hesaplananSinifNumarasi}. Sınıf";
							}
						}
						else if (hesaplananSinifNumarasi > 1)
						{
							// Eğer sınıf bilgisi alınamazsa, hesaplanan sınıftan bir düşür
							hesaplananSinifNumarasi = hesaplananSinifNumarasi - 1;
							hesaplananSinif = $"{hesaplananSinifNumarasi}. Sınıf";
						}
					}
					
					// ÖNEMLİ: Hesaplanan sınıf mevcut sınıftan farklıysa güncelle
					// Hem yukarı hem aşağı güncelleme yapılabilir (transkripte göre doğru sınıf)
					if (hesaplananSinifNumarasi != mevcutSinifNumarasi)
					{
						user.Sinif = hesaplananSinif;
							try
							{
								await _userManager.UpdateAsync(user);
								await _context.SaveChangesAsync();
							}
							catch { }
					}
				}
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
			sinifNumarasi = user.Sinif == "1. Sınıf" ? 1 : user.Sinif == "2. Sınıf" ? 2 : user.Sinif == "3. Sınıf" ? 3 : 4;
			var donemBazliDersler = new List<dynamic>();
			
			try
			{
				// Öğrencinin tüm ders kayıtlarını getir
				var tumKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id)
					.ToListAsync();

				// Tüm ders programlarını bir kerede getir (performans için)
				var tumDersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
				var tumDersProgramlariDict = new Dictionary<int, DersProgrami>();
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
						// sinifNumarasi zaten yukarıda tanımlı (satır 1115)
						if (!IsDersDonemeUygun(ders.DersAdi, yariyilDonem, sinifNumarasi))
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
			catch (Exception)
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
			var tumAlttanDersler = await GetAlttanDersler(user.Id);
			
			// ÖNEMLİ: Eğer FF dersler varsa ama DersProgramiId bulunamıyorsa, ders adına göre eşleştirme yap
			var alttanDersProgramiIds = tumAlttanDersler.Select(k => k.DersProgramiId).Distinct().ToList();
			var alttanDersProgramlari = await _context.DersProgramlari
				.Where(d => alttanDersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var alttanDersMap = alttanDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// ÖNEMLİ: DersProgramiId bulunamayan FF dersler için ders adına göre eşleştirme yap
			var bulunamayanAlttanDersler = tumAlttanDersler
				.Where(k => !alttanDersMap.ContainsKey(k.DersProgramiId))
				.ToList();
			
			if (bulunamayanAlttanDersler.Any())
			{
				// Ders adına göre eşleştirme yap
				foreach (var bulunamayanKayit in bulunamayanAlttanDersler)
				{
					// Ders adını kayıttan al (eğer varsa)
					// ÖNEMLİ: Eğer DersProgramiId bulunamıyorsa, aynı ders adına sahip ve aynı döneme ait ders programını bul
					var eslesenDers = await _context.DersProgramlari
						.Where(d => d.Bolum == user.Bolum && 
						           d.Donem == bulunamayanKayit.Donem &&
						           d.Sinif == user.Sinif)
						.FirstOrDefaultAsync();
					
					// Eğer eşleşen ders bulunamazsa, tüm ders programlarında ara
					if (eslesenDers == null)
					{
						// Öğrencinin FF aldığı dönemdeki dersleri ara
						var ffDonemDersleri = await _context.DersProgramlari
							.Where(d => d.Bolum == user.Bolum && 
							           d.Donem == bulunamayanKayit.Donem)
							.ToListAsync();
						
						// En uygun dersi bul (aynı dönem, aynı bölüm)
						eslesenDers = ffDonemDersleri.FirstOrDefault();
					}
					
					if (eslesenDers != null && !alttanDersMap.ContainsKey(eslesenDers.Id))
					{
						alttanDersMap[eslesenDers.Id] = eslesenDers;
						// DersProgramiId'yi güncelle
						bulunamayanKayit.DersProgramiId = eslesenDers.Id;
						try
						{
							await _context.SaveChangesAsync();
						}
						catch { }
					}
				}
			}
			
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
				.GroupBy(x => x.Ders.DersAdi) // Aynı ders adı için grupla
				.Select(g => g
					.OrderByDescending(x => x.Kayit.AkademikYil) // En son akademik yıl
					.ThenByDescending(x => x.Kayit.Donem) // En son dönem
					.ThenByDescending(x => x.Kayit.KayitTarihi) // En son kayıt tarihi
					.First()) // Sadece en son FF kaydını al
				.ToList();

			// ÖNEMLİ: Sınıf tekrarı yapan öğrenci için FF dersleri alttan ders olarak gösterilmemeli
			// Çünkü sınıf tekrarı yapan öğrenci FF ve DD derslerini normal dönem dersi olarak alacak
			// Bu kontrolü daha sonra yapacağız (donemTekrarGerekli kontrolünden sonra)

			// ÖNEMLİ: Çapraza kalma ve sınıf tekrarı uyarıları sadece AKTİF DÖNEMDEKİ TÜM derslerin finalleri (ve varsa bütleri) açıklandıktan sonra gösterilmeli
			// ÖNEMLİ: Bir dönemin BÜTÜN sınav notları girilmeden uyarı verilmemeli
			// Önce aktif dönemdeki (hedefYil, hedefDonem) TÜM ders kayıtlarını al
			var aktifDonemKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
				.ToListAsync();
			
			bool tumDerslerinNotlariAciklandiMi = true;
			
			// Aktif dönemde ders kaydı varsa, her ders için FinalNot veya ButNot girilmiş mi kontrol et
			if (aktifDonemKayitlari.Any())
			{
				// Her ders için FinalNot veya ButNot girilmiş mi kontrol et
				// ÖNEMLİ: Eğer bir ders için ne FinalNot ne de ButNot girilmişse, o ders için henüz not açıklanmamış demektir
				foreach (var kayit in aktifDonemKayitlari)
				{
					// Eğer bu ders için ne FinalNot ne de ButNot girilmişse, notlar henüz açıklanmamış
					if (!kayit.FinalNot.HasValue && !kayit.ButNot.HasValue)
					{
						tumDerslerinNotlariAciklandiMi = false;
						break;
					}
				}
			}
			else
			{
				// Aktif dönemde ders kaydı yoksa, notlar henüz açıklanmamış demektir
				tumDerslerinNotlariAciklandiMi = false;
			}
			
			// ÖNEMLİ: CheckDonemTekrar ve CheckCaprazaKalma için tüm geçmiş derslerin harf notu olması gerekiyor
			// Bu yüzden ayrı bir kontrol yapıyoruz
			var ogrencininTumKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
				.ToListAsync();
			
			// ÖNEMLİ: Sadece aktif dönemdeki TÜM derslerin notları açıklandıysa dönem tekrarı ve çapraza kalma kontrolü yap
			// Bir dönemin BÜTÜN sınav notları girilmeden uyarı verilmemeli
			bool donemTekrarGerekli = false;
			bool caprazaKaldiMi = false;
			
			// ÖNEMLİ: Aktif dönemdeki TÜM derslerin notları açıklandıysa VE geçmiş dönemlerde harf notu olan dersler varsa kontrol yap
			if (tumDerslerinNotlariAciklandiMi && ogrencininTumKayitlari.Any())
			{
				// Dönem tekrar kontrolü
				donemTekrarGerekli = CheckDonemTekrar(user.Id);
				
				// Çapraza kalma kontrolü (sadece dönem tekrarı gerekiyorsa kontrol et)
				if (donemTekrarGerekli)
				{
					caprazaKaldiMi = CheckCaprazaKalma(user.Id);
				}
			}
			
			// Sadece dönem tekrarı gerekiyorsa VE tüm derslerin notları açıklandıysa uyarıyı göster
			ViewBag.DonemTekrarGerekli = donemTekrarGerekli && tumDerslerinNotlariAciklandiMi;
			
			// Sadece çapraza kaldıysa VE tüm derslerin notları açıklandıysa uyarıyı göster
			ViewBag.CaprazaKaldiMi = caprazaKaldiMi && tumDerslerinNotlariAciklandiMi;
			string? oncekiSinifBilgisiDersAlma = null;
			
			
			// ÖNEMLİ: Sınıf tekrarı yapan öğrenci için bir önceki sınıfın bilgilerini al
			// Çapraza kalma durumunda da bir önceki sınıfın bilgilerini al
			if ((donemTekrarGerekli || caprazaKaldiMi) && tumDerslerinNotlariAciklandiMi)
			{
				// Sınıf tekrarı veya çapraza kalma durumunda bir önceki sınıfın bilgilerini al
				var sonIkiDonemBilgileri = GetSonIkiDonemSiniflari(user.Id);
				if (sonIkiDonemBilgileri.Count == 2)
				{
					oncekiSinifBilgisiDersAlma = sonIkiDonemBilgileri[1]; // Bir önceki dönemin sınıfı
					// ÖNEMLİ: Bir önceki sınıfın derslerini gösterirken hedef döneme ait olanları göstereceğiz
					// Örneğin: 1. sınıf Bahar'da FF aldıysa, 2. sınıf Bahar'da bu dersleri göster
				}
				// Eğer sonIkiDonemBilgileri'den oncekiSinif alınamazsa, sınıf numarasını bir azalt
				if (string.IsNullOrEmpty(oncekiSinifBilgisiDersAlma))
				{
					var mevcutSinifNumarasi = ParseSinif(user.Sinif);
					if (mevcutSinifNumarasi > 1)
					{
						oncekiSinifBilgisiDersAlma = $"{mevcutSinifNumarasi - 1}. Sınıf";
					}
				}
			}
			
			// ÖNEMLİ: Sınıf tekrarı yapan öğrenci için FF dersleri alttan ders olarak gösterilmemeli
			// Çünkü sınıf tekrarı yapan öğrenci FF ve DD derslerini normal dönem dersi olarak alacak
			// ÖNEMLİ: Sınıf tekrarı kontrolü için aktif dönemdeki notların açıklanmasını beklememeliyiz
			// Çünkü öğrenci ders alma zamanında henüz aktif dönemdeki notlar açıklanmamış olabilir
			// Sadece geçmiş dönemlerdeki notlara bakarak sınıf tekrarı kontrolü yapmalıyız
			
			// ÖNEMLİ: Sınıf tekrarı kontrolü için aktif dönemdeki notların açıklanmasını beklememeliyiz
			// Geçmiş dönemlerdeki notlara bakarak sınıf tekrarı kontrolü yapalım
			var donemTekrarGerekliGecmisNotlaraGore = false;
			if (ogrencininTumKayitlari.Any())
			{
				donemTekrarGerekliGecmisNotlaraGore = CheckDonemTekrar(user.Id);
			}
			
			// Eğer geçmiş notlara göre sınıf tekrarı gerekiyorsa, oncekiSinif'i belirle
			if (donemTekrarGerekliGecmisNotlaraGore && string.IsNullOrEmpty(oncekiSinifBilgisiDersAlma))
			{
				var sonIkiDonemBilgileri = GetSonIkiDonemSiniflari(user.Id);
				if (sonIkiDonemBilgileri.Count == 2)
				{
					oncekiSinifBilgisiDersAlma = sonIkiDonemBilgileri[1];
				}
				if (string.IsNullOrEmpty(oncekiSinifBilgisiDersAlma))
				{
					var mevcutSinifNumarasi = ParseSinif(user.Sinif);
					if (mevcutSinifNumarasi > 1)
					{
						oncekiSinifBilgisiDersAlma = $"{mevcutSinifNumarasi - 1}. Sınıf";
					}
				}
			}
			
			// Sınıf tekrarı kontrolü: Geçmiş notlara göre sınıf tekrarı gerekiyorsa filtreleme yap
			if (donemTekrarGerekliGecmisNotlaraGore && !caprazaKaldiMi && !string.IsNullOrEmpty(oncekiSinifBilgisiDersAlma))
			{
				// Sınıf tekrarı yapan öğrencinin bir önceki sınıfındaki FF ve DD derslerini bul
				var sinifTekrariFFVeDDKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id && 
					           (k.HarfNotu == "FF" || k.HarfNotu == "DD"))
					.ToListAsync();
				
				// FF ve DD derslerin ders programı bilgilerini getir
				var sinifTekrariFFVeDDDersProgramiIdsList = sinifTekrariFFVeDDKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
				var sinifTekrariFFVeDDDersProgramlari = await _context.DersProgramlari
					.Where(d => sinifTekrariFFVeDDDersProgramiIdsList.Contains(d.Id) &&
					           d.Sinif == oncekiSinifBilgisiDersAlma &&
					           d.Bolum == user.Bolum &&
					           d.Donem == hedefDonem)
					.ToListAsync();
				
				// FF ve DD derslerin ID'lerini ve ders adlarını al (hem ID hem de ders adına göre filtreleme yapacağız)
				var sinifTekrariFFVeDDDersProgramiIds = sinifTekrariFFVeDDDersProgramlari.Select(d => d.Id).ToHashSet();
				var sinifTekrariFFVeDDDersAdlari = sinifTekrariFFVeDDDersProgramlari.Select(d => d.DersAdi).ToHashSet(StringComparer.OrdinalIgnoreCase);
				
				// Alttan dersler listesinden sınıf tekrarı yapan öğrencinin FF ve DD derslerini çıkar
				// Hem ID hem de ders adına göre filtreleme yapıyoruz (ID eşleşmese bile ders adı eşleşirse çıkar)
				alttanDerslerDetay = alttanDerslerDetay
					.Where(x => x.Ders != null && 
					           !sinifTekrariFFVeDDDersProgramiIds.Contains(x.Ders.Id) &&
					           !sinifTekrariFFVeDDDersAdlari.Contains(x.Ders.DersAdi))
					.ToList();
			}
			
			ViewBag.AlttanDersler = alttanDerslerDetay;

			// ÖNEMLİ: Sınıf tekrarı durumunda öğrenci ders alma sayfasına girebilir
			// Sadece kendi döneminden ders alamaz, FF ve DD derslerini zorunlu almalı
			// Kalan dersleri de almak isterse alabilir
			// Bu yüzden Index'e yönlendirme yapmıyoruz, sadece uyarı gösterilecek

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
			ViewBag.OncekiSinif = oncekiSinifBilgisiDersAlma;

			// 3. ve 4. sınıf için seçmeli derslerin olup olmadığını kontrol et ve yoksa oluştur
			if ((user.Sinif == "3. Sınıf" || user.Sinif == "4. Sınıf") && !caprazaKaldiMi)
			{
				await EnsureSecmeliDerslerForOgrenciAsync(user.Sinif, hedefYil, hedefDonem);
			}

			// Çapraza kalan öğrenciler için bir önceki sınıfın FF derslerini getir
			var caprazaFFDersleri = new List<DersProgrami>();
			if (caprazaKaldiMi && !string.IsNullOrEmpty(oncekiSinifBilgisiDersAlma))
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
					           d.Sinif == oncekiSinifBilgisiDersAlma &&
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

			// ÖNEMLİ: Sınıf tekrarı yapan öğrenci için bir önceki sınıfın derslerini getir
			// Çapraza kalan öğrenciler için de bir önceki sınıfın FF derslerini getir
			// Normal öğrenciler için kendi sınıfının derslerini getir
			string? gosterilecekSinif = user.Sinif;
			if ((donemTekrarGerekli || caprazaKaldiMi) && tumDerslerinNotlariAciklandiMi && !string.IsNullOrEmpty(oncekiSinifBilgisiDersAlma))
			{
				// Sınıf tekrarı veya çapraza kalma durumunda bir önceki sınıfın derslerini göster
				gosterilecekSinif = oncekiSinifBilgisiDersAlma;
			}
			
			// Kendi dönemine ait dersleri getir (önce veritabanından çek, sonra bellekte filtrele)
			// ÖNEMLİ: Sınıf tekrarı yapan öğrenciler bir önceki sınıfın derslerini görmeli
			// ÖNEMLİ: Çapraza kalan öğrenciler kendi sınıfının derslerini alamaz, sadece bir önceki sınıfın FF derslerini alabilir
			// ÖNEMLİ: Veritabanında yanlış Donem değeri olabileceği için hem Donem=1 hem Donem=2 derslerini çekiyoruz
			// Sonra ders adına göre dönem kontrolü yaparak doğru olanları filtreleyeceğiz
			var tumDerslerDb = await _context.DersProgramlari
				.Where(d => d.Bolum == user.Bolum && 
				           d.Sinif == gosterilecekSinif && 
				           (d.Donem == 1 || d.Donem == 2)) // Hem Güz hem Bahar derslerini çek (yanlış Donem değeri olabilir)
				.ToListAsync();

			// Eski dummy dersleri filtrele - bellekte
			// ÖNEMLİ: Veritabanındaki Donem değeri artık doğru, bu yüzden d.Donem == hedefDonem kontrolü yeterli
			// Ekstra güvenlik için zorunlu dersler için IsDersDonemeUygun kontrolü de yapıyoruz
			// ÖNEMLİ: Seçmeli dersler için sadece veritabanındaki Donem kolonunu kullanıyoruz
			var sinifNumarasiForFilter = user.Sinif == "1. Sınıf" ? 1 : user.Sinif == "2. Sınıf" ? 2 : user.Sinif == "3. Sınıf" ? 3 : 4;
			
			var tumDersler = tumDerslerDb
				.Where(d => {
					// ÖNEMLİ: "Kontrol Sistemleri" ve "Algoritmaların Tasarımı ve Analizi" için özel kontrol
					// Bu dersler Bahar dönemi için olmalı ama IsDersDonemeUygun kontrolü yanlış sonuç verebilir
					var dersAdiTrimmed = d.DersAdi?.Trim() ?? "";
					var isKontrolSistemleri = dersAdiTrimmed.Contains("Kontrol Sistemleri", StringComparison.OrdinalIgnoreCase);
					var isAlgoritmaTasarimi = dersAdiTrimmed.Contains("Algoritmaların Tasarımı", StringComparison.OrdinalIgnoreCase) || 
					                           dersAdiTrimmed.Contains("Algoritma Tasarımı", StringComparison.OrdinalIgnoreCase);
					
					// Bu dersler için özel kontrol - IsDersDonemeUygun kontrolünü atla
					if (isKontrolSistemleri || isAlgoritmaTasarimi)
					{
						// Bu dersler Bahar dönemi için (Donem=2), sadece Donem kontrolü yeterli
						return !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
						       !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
						       d.Donem == hedefDonem;
					}
					
					// Diğer dersler için normal kontrol
					return !d.DersAdi.StartsWith("Ders ") && 
					       !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
					       !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
				           d.Donem == hedefDonem &&
					       (d.IsSecmeli || IsDersDonemeUygun(d.DersAdi, hedefDonem, sinifNumarasiForFilter));
				})
				.OrderByDescending(d => d.IsSecmeli)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// ÖNEMLİ: Sınıf tekrarı yapan öğrenciler için bir önceki sınıfın derslerini göster
			// FF ve DD dersleri zorunlu, yüksek not verdiği dersleri opsiyonel alabilir
			var sinifTekrariFFDersleri = new List<DersProgrami>();
			var sinifTekrariYuksekNotDersleri = new List<DersProgrami>();

			// Lambda ifadelerinde kullanmak için yerel kopyalar oluştur
			var donemTekrarGerekliKopya = donemTekrarGerekli;
			var oncekiSinifBilgisiDersAlmaKopya = oncekiSinifBilgisiDersAlma;

			if (donemTekrarGerekliKopya && tumDerslerinNotlariAciklandiMi && !string.IsNullOrEmpty(oncekiSinifBilgisiDersAlmaKopya) && !caprazaKaldiMi)
			{
				// Sınıf tekrarı yapan öğrenci için bir önceki sınıfın derslerini getir
				// Önce bir önceki sınıfın FF ve DD derslerini bul (her ikisi de zorunlu)
				var oncekiSinifFFVeDDKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id && 
					           (k.HarfNotu == "FF" || k.HarfNotu == "DD"))
					.ToListAsync();

				// FF ve DD derslerin ders programı bilgilerini getir
				var oncekiSinifFFVeDDDersProgramiIds = oncekiSinifFFVeDDKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
				var oncekiSinifFFVeDDDersProgramlari = await _context.DersProgramlari
					.Where(d => oncekiSinifFFVeDDDersProgramiIds.Contains(d.Id) &&
					           d.Sinif == oncekiSinifBilgisiDersAlmaKopya &&
					           d.Bolum == user.Bolum &&
					           d.Donem == hedefDonem)
					.ToListAsync();

				var oncekiSinifFFVeDDDersMap = oncekiSinifFFVeDDDersProgramlari.ToDictionary(d => d.Id, d => d);

				// FF ve DD derslerini zorunlu olarak işaretle
				var oncekiSinifFFVeDDDersAdlari = oncekiSinifFFVeDDKayitlari
					.Where(k => oncekiSinifFFVeDDDersMap.ContainsKey(k.DersProgramiId) &&
					           !(k.AkademikYil == hedefYil && k.Donem == hedefDonem))
					.GroupBy(k => oncekiSinifFFVeDDDersMap[k.DersProgramiId].DersAdi)
					.Select(g => g.OrderByDescending(k => k.KayitTarihi).First())
					.Select(k => oncekiSinifFFVeDDDersMap[k.DersProgramiId].DersAdi)
					.ToHashSet(StringComparer.OrdinalIgnoreCase);

				sinifTekrariFFDersleri = oncekiSinifFFVeDDDersProgramlari
					.Where(d => oncekiSinifFFVeDDDersAdlari.Contains(d.DersAdi) &&
					           !d.DersAdi.StartsWith("Ders ") && 
					           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
					           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
					.ToList();

				// Bir önceki sınıfın yüksek not verdiği dersleri bul (FF ve DD değil, geçmiş notlar)
				var oncekiSinifYuksekNotKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id && 
					           !string.IsNullOrEmpty(k.HarfNotu) &&
					           k.HarfNotu != "FF" &&
					           k.HarfNotu != "DD" &&
					           k.HarfNotu != "-" &&
					           k.HarfNotu != "M" &&
					           k.HarfNotu != "G")
					.ToListAsync();

				var oncekiSinifYuksekNotDersProgramiIds = oncekiSinifYuksekNotKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
				var oncekiSinifYuksekNotDersProgramlari = await _context.DersProgramlari
					.Where(d => oncekiSinifYuksekNotDersProgramiIds.Contains(d.Id) &&
					           d.Sinif == oncekiSinifBilgisiDersAlmaKopya &&
					           d.Bolum == user.Bolum &&
					           d.Donem == hedefDonem &&
					           !d.IsSecmeli) // Sadece zorunlu dersler
					.ToListAsync();

				sinifTekrariYuksekNotDersleri = oncekiSinifYuksekNotDersProgramlari
					.Where(d => !d.DersAdi.StartsWith("Ders ") && 
					           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
					           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
					.ToList();

				// Sınıf tekrarı yapan öğrenci için: FF dersleri + yüksek not verdiği dersleri göster
				tumDersler = sinifTekrariFFDersleri.Concat(sinifTekrariYuksekNotDersleri)
					.DistinctBy(d => d.DersAdi)
					.OrderByDescending(d => sinifTekrariFFDersleri.Any(ff => ff.DersAdi == d.DersAdi)) // FF dersleri önce
					.ThenBy(d => d.DersAdi)
					.ToList();
				
				ViewBag.SinifTekrariFFDersleri = sinifTekrariFFDersleri.Select(d => d.Id).ToHashSet();
				ViewBag.SinifTekrariYuksekNotDersleri = sinifTekrariYuksekNotDersleri.Select(d => d.Id).ToHashSet();
				ViewBag.OncekiSinif = oncekiSinifBilgisiDersAlma;
			}
			// Çapraza kalan öğrenciler için: Kendi sınıfının derslerini kaldır, bir önceki sınıfın FF derslerini ekle
			else if (caprazaKaldiMi && caprazaFFDersleri.Any())
			{
				tumDersler = caprazaFFDersleri; // Sadece bir önceki sınıfın FF derslerini göster
				ViewBag.CaprazaFFDersleri = true;
				ViewBag.OncekiSinif = oncekiSinifBilgisiDersAlma;
			}
			else
			{
				ViewBag.CaprazaFFDersleri = false;
				ViewBag.SinifTekrariFFDersleri = new HashSet<int>();
				ViewBag.SinifTekrariYuksekNotDersleri = new HashSet<int>();
			}

			// Üstten ders alma kontrolü (MADDE 15/4: AGNO >= 2.50 ve alttan ders yoksa)
			// ÖNEMLİ: 1. sınıf öğrencileri hiçbir şartta üstten ders alamaz
			// Alttan dersi olan hiç kimse üstten ders alamaz (sadece hedef dönem değil, tüm alttan dersler kontrol edilir)
			
			// AGNO ve sınıf numarasını hesapla (agno zaten yukarıda tanımlı, sadece güncelle)
			agno = CalculateAGNO(user.Id);
			ViewBag.AGNO = agno;
			sinifNumarasi = user.Sinif == "1. Sınıf" ? 1 : user.Sinif == "2. Sınıf" ? 2 : user.Sinif == "3. Sınıf" ? 3 : 4;
			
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
					// ÖNEMLİ: Veritabanında yanlış Donem değeri olabileceği için hem Donem=1 hem Donem=2 derslerini çekiyoruz
					// Sonra ders adına göre dönem kontrolü yaparak doğru olanları filtreleyeceğiz
					var usttenDerslerDb = await _context.DersProgramlari
						.Where(d => d.Bolum == user.Bolum && 
						           d.Sinif == ustSinif && 
						           (d.Donem == 1 || d.Donem == 2)) // Hem Güz hem Bahar derslerini çek (yanlış Donem değeri olabilir)
						.ToListAsync();

					// Eski dummy dersleri filtrele - bellekte
					// ÖNEMLİ: Üstten dersler için bir üst sınıfın o dönemindeki TÜM dersleri gösterilir (zorunlu + seçmeli)
					// Öğrenci istediği dersleri seçebilir, maksimum 45 kredi limiti vardır
					// ÖNEMLİ: Seçmeli dersler için dönem kontrolü veritabanındaki Donem kolonuna göre yapılmalı
					// Zorunlu dersler için ders adına göre dönem kontrolü yapılmalı (IsDersDonemeUygun)
					// ÖNEMLİ: 4. sınıf Bahar dersleri için özel kontrol (zorunlu + seçmeli)
					usttenDersler = usttenDerslerDb
						.Where(d => {
							// ÖNEMLİ: 4. sınıf Bahar dersleri için özel kontrol
							var dersAdiTrimmed = d.DersAdi?.Trim() ?? "";
							
							// 4. sınıf Bahar zorunlu dersleri
							var is4SinifBaharZorunluDersi = (dersAdiTrimmed.Contains("Seçmeli Tasarım II", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Staj", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Bilgisayar Müh. Lab", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Bilgisayar Mühendisliği Lab", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Bilgisayar Müh. Uygulamaları", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Bilgisayar Mühendisliği Uygulamaları", StringComparison.OrdinalIgnoreCase));
							
							// 4. sınıf Bahar seçmeli dersleri
							var is4SinifBaharSecmeliDersi = (dersAdiTrimmed.Contains("Seçmeli Ders VII", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Seçmeli Ders 7", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Fakülte Teknik Seçmeli Ders", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Üniversite Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase) ||
							                                  dersAdiTrimmed.Contains("Üniversite Seçmeli Ders 4", StringComparison.OrdinalIgnoreCase));
							
							// 4. sınıf Bahar dersleri için özel kontrol (zorunlu + seçmeli) - IsDersDonemeUygun kontrolünü atla
							if ((is4SinifBaharZorunluDersi || is4SinifBaharSecmeliDersi) && ustSinif == "4. Sınıf" && hedefDonem == 2)
							{
								// Bu dersler Bahar dönemi için
								// Zorunlu dersler için: Donem kontrolü yap
								// Seçmeli dersler için: Donem kontrolünü atla (veritabanında yanlış olabilir), sadece ders adı kontrolü yeterli
								var donemKontrolu = is4SinifBaharZorunluDersi ? d.Donem == hedefDonem : true; // Seçmeli dersler için Donem kontrolünü atla
								var result = !d.DersAdi.StartsWith("Ders ") && 
						           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
								           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
								           donemKontrolu;
								return result;
							}
							
							// Diğer dersler için normal kontrol
							var normalResult = !d.DersAdi.StartsWith("Ders ") && 
							           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
							           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
						           // ÖNEMLİ: "Otomata Teorisi" kesinlikle Güz döneminde filtrelenmeli
						           !(hedefDonem == 1 && d.DersAdi.Equals("Otomata Teorisi", StringComparison.OrdinalIgnoreCase)) &&
						           // ÖNEMLİ: Seçmeli dersler için dönem kontrolü veritabanındaki Donem kolonuna göre yapılmalı
						           // Zorunlu dersler için ders adına göre dönem kontrolü yapılmalı
							           (d.IsSecmeli ? d.Donem == hedefDonem : IsDersDonemeUygun(d.DersAdi, hedefDonem));
							return normalResult;
						})
						.OrderBy(d => d.DersAdi)
						.ToList();
				}
			}
			ViewBag.UsttenDersler = usttenDersler;

			// ogretmenMap zaten yukarıda tanımlı (satır 592), sadece eksik öğretmenleri ekle
			// PERFORMANS OPTİMİZASYONU: N+1 sorgu problemini çözmek için toplu sorgu
			var eksikOgretmenIds = tumDersler.Concat(usttenDersler)
				.Where(d => !ogretmenMap.ContainsKey(d.OgretmenId))
				.Select(d => d.OgretmenId)
				.Distinct()
				.ToList();
			
			if (eksikOgretmenIds.Any())
			{
				// Tüm eksik öğretmenleri tek bir sorguda al
				var eksikOgretmenler = await _context.Users
					.Where(u => eksikOgretmenIds.Contains(u.Id))
					.Select(u => new { u.Id, u.Email })
					.ToListAsync();
				
				// Dictionary'yi doldur
				foreach (var ogretmen in eksikOgretmenler)
				{
					ogretmenMap[ogretmen.Id] = ogretmen.Email ?? "Bilinmiyor";
				}
				
				// Eğer bazı öğretmenler bulunamadıysa, onları da ekle
				foreach (var ogretmenId in eksikOgretmenIds)
				{
					if (!ogretmenMap.ContainsKey(ogretmenId))
					{
						ogretmenMap[ogretmenId] = "Bilinmiyor";
					}
				}
			}
			ViewBag.Ogretmenler = ogretmenMap;

			// Mevcut kayıtları kontrol et (sadece seçmeli dersler için kontenjan sayısı için kullanılacak)
			var mevcutKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && k.AkademikYil == hedefYil && k.Donem == hedefDonem)
				.ToListAsync();

			// Mevcut kayıtlardaki ders ID'lerini seçili olarak işaretle (başarılı kayıt sonrası seçimleri göstermek için)
			var seciliIds = mevcutKayitlar.Select(k => k.DersProgramiId).ToList();
			
			// Zorunlu derslerin kayıtlı olup olmadığını kontrol et
			// ÖNEMLİ: Zorunlu dersler kaydedilmeden üstten dersler tıklanamamalı
			// Bu kontrol zorunluDersler tanımlandıktan sonra yapılacak (satır 1533'ten sonra)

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
			// ÖNEMLİ: Seçmeli dersler için IsDersDonemeUygun kontrolü yapılmamalı, çünkü seçmeli derslerin adları "I" veya "II" ile bitmiyor
			// Seçmeli dersler için veritabanındaki Donem kolonunu kullan
			// ÖNEMLİ: Çapraza kalan öğrenciler seçmeli ders alamaz, sadece FF derslerini alabilir
			// Normal öğrenciler için kendi sınıfının seçmeli derslerini göster
			var secmeliDersler = new List<DersProgrami>();
			if (!caprazaKaldiMi)
			{
				// Normal öğrenciler için seçmeli dersleri göster
				// ÖNEMLİ: Sınıf tekrarı yapan öğrenciler için de seçmeli dersler gösterilmeli (bir önceki sınıfın seçmeli dersleri)
				// ÖNEMLİ: Seçmeli dersler için dönem kontrolü veritabanındaki Donem kolonuna göre yapılmalı
				secmeliDersler = tumDersler
					.Where(d => d.IsSecmeli && d.Donem == hedefDonem) // Seçmeli dersler için veritabanındaki Donem kolonunu kullan
					.ToList();
			}
			
			// PERFORMANS OPTİMİZASYONU: N+1 sorgu problemini çözmek için toplu sorgu
			var secmeliDersIds = secmeliDersler.Select(d => d.Id).ToList();
			var secmeliKayitSayilari = new Dictionary<int, int>();
			if (secmeliDersIds.Any())
			{
				// Tüm seçmeli dersler için kayıt sayılarını tek bir sorguda al
				var kayitSayilari = await _context.OgrenciDersKayitlari
					.Where(k => secmeliDersIds.Contains(k.DersProgramiId) && 
					           k.AkademikYil == hedefYil && 
					           k.Donem == hedefDonem)
					.GroupBy(k => k.DersProgramiId)
					.Select(g => new { DersProgramiId = g.Key, Count = g.Count() })
					.ToListAsync();
				
				// Dictionary'yi doldur
				foreach (var ders in secmeliDersler)
				{
					var kayitSayisi = kayitSayilari.FirstOrDefault(k => k.DersProgramiId == ders.Id)?.Count ?? 0;
					secmeliKayitSayilari[ders.Id] = kayitSayisi;
				}
			}
			ViewBag.SecmeliKayitSayilari = secmeliKayitSayilari;

			// Öğrencinin daha önce aldığı seçmeli dersleri bul (tüm dönemlerde)
			// Bu bilgiyi seçmeli ders gruplarında göstermek için kullanacağız
			var ogrencininAldigiSecmeliDersler = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           k.IsSecmeli &&
				           !string.IsNullOrEmpty(k.HarfNotu) && 
				           k.HarfNotu != "-" && 
				           k.HarfNotu != "M" && 
				           k.HarfNotu != "G")
				.ToListAsync();
			
			// Ders programı bilgilerini getir
			var secmeliDersProgramiIds = ogrencininAldigiSecmeliDersler.Select(k => k.DersProgramiId).Distinct().ToList();
			var secmeliDersProgramlari = new Dictionary<int, DersProgrami>();
			if (secmeliDersProgramiIds.Any())
			{
				var dersProgramlari = await _context.DersProgramlari
					.Where(d => secmeliDersProgramiIds.Contains(d.Id))
					.ToListAsync();
				secmeliDersProgramlari = dersProgramlari.ToDictionary(d => d.Id, d => d);
			}
			
			// Öğrencinin aldığı seçmeli dersleri SecmeliGrupId'ye göre grupla
			var ogrencininSecmeliDersGruplari = ogrencininAldigiSecmeliDersler
				.Where(k => secmeliDersProgramlari.ContainsKey(k.DersProgramiId) && 
				           secmeliDersProgramlari[k.DersProgramiId].SecmeliGrupId.HasValue)
				.GroupBy(k => secmeliDersProgramlari[k.DersProgramiId].SecmeliGrupId.Value)
				.ToDictionary(g => g.Key, g => {
					var enSonKayit = g.OrderByDescending(k => k.AkademikYil)
						.ThenByDescending(k => k.Donem)
						.ThenByDescending(k => k.KayitTarihi)
						.First();
					return secmeliDersProgramlari[enSonKayit.DersProgramiId].DersAdi;
				});
			
			ViewBag.OgrencininSecmeliDersIsimleri = ogrencininSecmeliDersGruplari;

			// Seçmeli dersleri grupla (SecmeliGrupId'ye göre)
			// ÖNEMLİ: "Seçmeli Ders III", "Seçmeli Ders IV", "Üniversite Seçmeli Ders II" gibi isimler grup adlarıdır
			// Bu derslerin SecmeliGrupId'si yoksa, grup adı olarak kullanılmalı ve altında gerçek seçmeli dersler gösterilmeli
			var secmeliDersGruplari = secmeliDersler
				.Where(d => d.SecmeliGrupId.HasValue)
				.GroupBy(d => d.SecmeliGrupId.Value)
				.Select(g => new
				{
					GrupId = g.Key,
					Dersler = g.OrderBy(d => d.Id).ToList(), // İki ders: ilk ders ve ikinci ders
					GrupAdi = (string)null // Grup adı şimdilik null, derslerden alınacak
				})
				.ToList();
			
			// Grup adı olarak kullanılması gereken dersleri bul (SecmeliGrupId'si olmayan ama grup adı olan dersler)
			// Bu dersler grup adı olarak gösterilmeli, seçilebilir dersler olarak değil
			var grupAdiDersleri = secmeliDersler
				.Where(d => !d.SecmeliGrupId.HasValue && 
				           (d.DersAdi.Contains("Seçmeli Ders", StringComparison.OrdinalIgnoreCase) || 
				            d.DersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase)) &&
				           (d.DersAdi.Contains("III", StringComparison.OrdinalIgnoreCase) || 
				            d.DersAdi.Contains("IV", StringComparison.OrdinalIgnoreCase) ||
				            (d.DersAdi.Contains("II", StringComparison.OrdinalIgnoreCase) && !d.DersAdi.Contains("III", StringComparison.OrdinalIgnoreCase)) ||
				            d.DersAdi.Contains("V", StringComparison.OrdinalIgnoreCase) ||
				            d.DersAdi.Contains("VI", StringComparison.OrdinalIgnoreCase) ||
				            d.DersAdi.Contains("VII", StringComparison.OrdinalIgnoreCase) ||
				            d.DersAdi.Contains("VIII", StringComparison.OrdinalIgnoreCase)))
				.ToList();
			
			// Her grup adı için, aynı SecmeliGrupId'ye sahip dersleri bul ve grup adını ayarla
			foreach (var grupAdiDers in grupAdiDersleri)
			{
				// Grup adı dersinin adına göre SecmeliGrupId'yi belirle
				int? grupId = null;
				if (grupAdiDers.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
					grupId = 1;
				else if (grupAdiDers.DersAdi.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
					grupId = 2;
				else if (grupAdiDers.DersAdi.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
					grupId = 3;
				else if (grupAdiDers.DersAdi.Contains("Seçmeli Ders V", StringComparison.OrdinalIgnoreCase))
					grupId = 1;
				else if (grupAdiDers.DersAdi.Contains("Seçmeli Ders VI", StringComparison.OrdinalIgnoreCase))
					grupId = 2;
				else if (grupAdiDers.DersAdi.Contains("Üniversite Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
					grupId = 3;
				else if (grupAdiDers.DersAdi.Contains("Seçmeli Ders VII", StringComparison.OrdinalIgnoreCase))
					grupId = 1;
				else if (grupAdiDers.DersAdi.Contains("Fakülte Teknik Seçmeli Ders", StringComparison.OrdinalIgnoreCase))
					grupId = 2;
				else if (grupAdiDers.DersAdi.Contains("Üniversite Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
					grupId = 3;
				
				if (grupId.HasValue)
				{
					// Bu grup ID'sine sahip dersleri bul
					var grupDersleri = secmeliDersler
						.Where(d => d.SecmeliGrupId == grupId.Value)
						.OrderBy(d => d.Id)
						.ToList();
					
					// Mevcut grup var mı kontrol et
					var mevcutGrup = secmeliDersGruplari.FirstOrDefault(g => g.GrupId == grupId.Value);
					if (mevcutGrup != null)
					{
						// Mevcut grubun grup adını ayarla
						var index = secmeliDersGruplari.IndexOf(mevcutGrup);
						secmeliDersGruplari[index] = new
						{
							GrupId = grupId.Value,
							Dersler = mevcutGrup.Dersler,
							GrupAdi = grupAdiDers.DersAdi // Grup adını ayarla
						};
					}
					else if (grupDersleri.Any())
					{
						// Yeni grup oluştur
						secmeliDersGruplari.Add(new
						{
							GrupId = grupId.Value,
							Dersler = grupDersleri,
							GrupAdi = grupAdiDers.DersAdi // Grup adını ayarla
						});
					}
				}
			}
			
			ViewBag.SecmeliDersGruplari = secmeliDersGruplari;

			// mufredatDersleri zaten yukarıda tanımlı (satır 520)
			// Zorunlu dersleri sadece müfredat panelindeki derslerden filtrele
			// ÖNEMLİ: Sadece hedef döneme ait zorunlu dersleri göster
			// Veritabanındaki Donem değeri artık doğru, bu yüzden d.Donem == hedefDonem kontrolü yeterli
			// Aynı ders adından birden fazla varsa sadece birini al (duplicate'leri kaldır)
			// ÖNEMLİ: "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir, seçmeli değil!
			// sinifNumarasi zaten yukarıda tanımlı (satır 861), sadece güncelle
			sinifNumarasi = user.Sinif == "1. Sınıf" ? 1 : user.Sinif == "2. Sınıf" ? 2 : user.Sinif == "3. Sınıf" ? 3 : 4;
			
			var zorunluDersler = tumDersler
				.Where(d => {
					// Seçmeli ders kontrolü - "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir
					var isSecmeli = d.IsSecmeli;
					if (d.DersAdi.Contains("Seçmeli Tasarım", StringComparison.OrdinalIgnoreCase))
					{
						isSecmeli = false; // "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir
					}
					
					// ÖNEMLİ: "Kontrol Sistemleri" ve "Algoritmaların Tasarımı ve Analizi" için özel kontrol
					// Bu dersler Bahar dönemi için olmalı ama IsDersDonemeUygun kontrolü yanlış sonuç verebilir
					var dersAdiTrimmed = d.DersAdi?.Trim() ?? "";
					var isKontrolSistemleri = dersAdiTrimmed.Contains("Kontrol Sistemleri", StringComparison.OrdinalIgnoreCase);
					var isAlgoritmaTasarimi = dersAdiTrimmed.Contains("Algoritmaların Tasarımı", StringComparison.OrdinalIgnoreCase) || 
					                           dersAdiTrimmed.Contains("Algoritma Tasarımı", StringComparison.OrdinalIgnoreCase);
					
					// Bu dersler için özel dönem kontrolü
					bool donemUygun = false;
					if (isKontrolSistemleri || isAlgoritmaTasarimi)
					{
						// Bu dersler Bahar dönemi için (Donem=2)
						donemUygun = hedefDonem == 2 && d.Donem == 2;
					}
					else
					{
						// Diğer dersler için normal kontrol
						var isDersDonemeUygunResult = IsDersDonemeUygun(d.DersAdi, hedefDonem, sinifNumarasi);
						donemUygun = d.Donem == hedefDonem && isDersDonemeUygunResult;
					}
					
					var mufredatContains = mufredatDersleri.ContainsKey(user.Sinif) && mufredatDersleri[user.Sinif].Contains(d.DersAdi);
					var result = !isSecmeli && mufredatContains && donemUygun;
					
					return result;
				})
				.GroupBy(d => d.DersAdi)
				.Select(g => g.First()) // Aynı ders adından sadece birini al
				.ToList();

			// Her sınıf için standart kredi: 30 kredi (1. ve 2. sınıf için 30, 3. ve 4. sınıf için 30)
			var toplamGerekenKredi = 30;

			// ZORUNLU DERSLER TAMAMLANDI KONTROLÜ
			// Üstten ders alabilen öğrenci için, zorunlu derslerin veritabanında kayıtlı olup olmadığını kontrol et
			var zorunluDerslerTamamlandi = false;
			if (usttenDersAlabilir && zorunluDersler.Any())
			{
				// Mevcut kayıtlarda zorunlu derslerin kayıtlı olup olmadığını kontrol et
				var mevcutZorunluDersIds = mevcutKayitlar
					.Where(k => !k.IsAlttan && !k.IsUstten) // Alttan ve üstten dersler hariç
					.Select(k => k.DersProgramiId)
					.ToHashSet();
				
				var zorunluDersIds = zorunluDersler.Select(z => z.Id).ToHashSet();
				
				// Tüm zorunlu dersler mevcut kayıtlarda var mı?
				zorunluDerslerTamamlandi = zorunluDersIds.All(id => mevcutZorunluDersIds.Contains(id));
			}
			else
			{
				// Üstten ders alamıyorsa veya zorunlu ders yoksa, tamamlandı sayılır
				zorunluDerslerTamamlandi = true;
			}
			ViewBag.ZorunluDerslerTamamlandi = zorunluDerslerTamamlandi;

			// ÖNEMLİ: Model oluşturmadan önce user bilgilerinin dolu olduğundan emin ol
			// Eğer hala boşsa varsayılan değerler kullan ve veritabanına kaydet
			var modelBolum = user.Bolum;
			var modelSinif = user.Sinif;
			
			if (string.IsNullOrWhiteSpace(modelBolum))
			{
				modelBolum = "Bilgisayar Mühendisliği";
				user.Bolum = modelBolum;
				try
				{
					await _userManager.UpdateAsync(user);
					await _context.SaveChangesAsync();
				}
				catch { }
			}
			if (string.IsNullOrWhiteSpace(modelSinif))
			{
				modelSinif = "1. Sınıf";
				user.Sinif = modelSinif;
				try
				{
					await _userManager.UpdateAsync(user);
					await _context.SaveChangesAsync();
				}
				catch { }
			}
			
			var viewModel = new DersKayitViewModel
			{
				AkademikYil = hedefYil,
				Donem = hedefDonem,
				Sinif = modelSinif,
				Bolum = modelBolum,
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
				// User bilgilerini kullanarak model oluştur (eğer user null değilse)
				// ÖNEMLİ: Model'deki Bolum ve Sinif boş olmamalı, yoksa View'da hata mesajı gösterilir
				var catchBolum = user?.Bolum;
				var catchSinif = user?.Sinif;
				
				if (string.IsNullOrWhiteSpace(catchBolum))
				{
					catchBolum = "Bilgisayar Mühendisliği";
				}
				if (string.IsNullOrWhiteSpace(catchSinif))
				{
					catchSinif = "1. Sınıf";
				}
				
				var emptyModel = new DersKayitViewModel
				{
					AkademikYil = hedefYil > 0 ? hedefYil : DateTime.Now.Year,
					Donem = hedefDonem > 0 ? hedefDonem : (DateTime.Now.Month >= 9 ? 1 : 2),
					Sinif = catchSinif,
					Bolum = catchBolum,
					ZorunluDersler = new List<DersProgrami>(),
					SecmeliDersler = new List<DersProgrami>(),
					SeciliDersIds = new List<int>(),
					SecmeliZorunluAdet = 0,
					MevcutToplamKredi = 0,
					ToplamGerekenKredi = 30
				};
				
				// ViewBag'leri boş değerlerle set et (null reference exception'ı önlemek için)
				ViewBag.DonemBazliDersler = new List<dynamic>();
				ViewBag.AktifYil = hedefYil > 0 ? hedefYil : DateTime.Now.Year;
				ViewBag.AktifDonem = hedefDonem > 0 ? hedefDonem : (DateTime.Now.Month >= 9 ? 1 : 2);
				ViewBag.AlttanDersler = new List<dynamic>();
				ViewBag.UsttenDersler = new List<DersProgrami>();
				ViewBag.UsttenDersAlabilir = false;
				ViewBag.AGNO = 0.0;
				ViewBag.Ogretmenler = new Dictionary<string, string>();
				ViewBag.SecmeliKayitSayilari = new Dictionary<int, int>();
				// ÖNEMLİ: Kayıt zamanı kontrolü - hata durumunda bile buton görünür olmalı
				try
				{
					var kayitZamaniAktifCatch = await IsDersKayitZamaniAktif(hedefYil > 0 ? hedefYil : DateTime.Now.Year, hedefDonem > 0 ? hedefDonem : (DateTime.Now.Month >= 9 ? 1 : 2));
					ViewBag.KayitZamaniAktif = kayitZamaniAktifCatch;
				}
				catch
				{
					// Hata durumunda varsayılan olarak true yap (buton görünür olsun)
					ViewBag.KayitZamaniAktif = true;
				}
				ViewBag.ErrorMessage = $"Bir hata oluştu: {ex.Message}. Lütfen admin ile iletişime geçin.";
				
				return View("DersAlma", emptyModel);
			}
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersAlmaSubmit(int donem, int akademikYil, List<int> selectedDersIds, List<int> selectedAlttanDersIds, List<int> selectedUsttenDersIds)
		{
			// User'ı try bloğu dışında tanımla (catch bloğunda kullanılabilmesi için)
			ApplicationUser user = null;
			try
			{
			user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Bölüm ve sınıf kontrolü - Eğer boşsa otomatik doldur
			// ÖNEMLİ: Önce veritabanından fresh user bilgisini al (cache sorunlarını önlemek için)
			user = await _userManager.FindByIdAsync(user.Id);
			if (user == null)
			{
				TempData["Error"] = "Kullanıcı bilgileri bulunamadı. Lütfen tekrar giriş yapın.";
				return RedirectToAction("Login", "Account");
			}
			
			if (string.IsNullOrWhiteSpace(user.Bolum))
			{
				user.Bolum = "Bilgisayar Mühendisliği";
				try
				{
					await _userManager.UpdateAsync(user);
					await _context.SaveChangesAsync();
				}
				catch
				{
					// Hata olsa bile devam et
				}
			}
			
			if (string.IsNullOrWhiteSpace(user.Sinif))
			{
				// Email'den sınıf numarasını çıkar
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
									sinif = siniflar[0];
								}
								else
								{
									if (int.TryParse(numaraStr, out var ogrenciNo))
									{
										sinif = siniflar[ogrenciNo % siniflar.Length];
									}
									else
									{
										sinif = siniflar[0];
									}
								}
							}
						}
					}
				}
				catch
				{
					sinif = siniflar[0];
				}
				
				user.Sinif = sinif;
				try
				{
					await _userManager.UpdateAsync(user);
					await _context.SaveChangesAsync();
				}
				catch
				{
					// Hata olsa bile devam et
				}
			}
			
			// ÖNEMLİ: Son bir kontrol - eğer hala boşsa hata ver
			if (string.IsNullOrWhiteSpace(user.Bolum) || string.IsNullOrWhiteSpace(user.Sinif))
			{
				TempData["Error"] = $"Ders alma işlemi için bölüm ve sınıf bilgilerinizin tanımlı olması gerekir. Bölüm: '{user.Bolum}', Sınıf: '{user.Sinif}'. Lütfen admin ile iletişime geçin.";
				return RedirectToAction("DersAlma", new { donem = donem, akademikYil = akademikYil });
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

			// ÖNEMLİ: Form'dan gelen değerleri HER ZAMAN Request.Form'dan al (model binding sorunlarını önlemek için)
			// Model binding bazen çalışmıyor, bu yüzden her zaman Request.Form'dan al
			var formDersIds = Request.Form["selectedDersIds"];
			if (formDersIds.Count > 0)
			{
				selectedDersIds = formDersIds.Select(v => int.Parse(v.ToString())).ToList();
			}
			else if (selectedDersIds == null)
			{
				selectedDersIds = new List<int>();
			}
			
			var formAlttanDersIds = Request.Form["selectedAlttanDersIds"];
			if (formAlttanDersIds.Count > 0)
			{
				selectedAlttanDersIds = formAlttanDersIds.Select(v => int.Parse(v.ToString())).ToList();
			}
			else if (selectedAlttanDersIds == null)
			{
				selectedAlttanDersIds = new List<int>();
			}
			
			var formUsttenDersIds = Request.Form["selectedUsttenDersIds"];
			if (formUsttenDersIds.Count > 0)
			{
				selectedUsttenDersIds = formUsttenDersIds.Select(v => int.Parse(v.ToString())).ToList();
			}
			else if (selectedUsttenDersIds == null)
			{
				selectedUsttenDersIds = new List<int>();
			}
			
			// Normal seçmeli ders gruplarından seçilen dersleri de ekle (radio button'lar)
			// Yeni format: secmeliGrup_Sinif_Donem_GrupId_Index
			foreach (var key in Request.Form.Keys)
			{
				if (key != null && (key.StartsWith("secmeliGrup@") || key.StartsWith("secmeliGrup_")))
				{
					var value = Request.Form[key].ToString();
					if (!string.IsNullOrEmpty(value) && int.TryParse(value, out var dersId))
					{
						if (!selectedDersIds.Contains(dersId))
						{
							selectedDersIds.Add(dersId);
						}
					}
				}
			}
			
			// Üstten seçmeli ders gruplarından seçilen dersleri de ekle (radio button'lar)
			foreach (var key in Request.Form.Keys)
			{
				if (key != null && key.StartsWith("usttenSecmeliGrup"))
				{
					var value = Request.Form[key].ToString();
					if (!string.IsNullOrEmpty(value) && int.TryParse(value, out var dersId))
					{
						if (!selectedUsttenDersIds.Contains(dersId))
						{
							selectedUsttenDersIds.Add(dersId);
						}
					}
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
			// Aynı sınıfta iki dönem üst üste 2 altında → Sınıf tekrarı
			else if (donemTekrarGerekli)
			{
				// ÖNEMLİ: Sınıf tekrarı yapan öğrenci bir önceki sınıfın derslerini alabilir
				// FF dersleri zorunlu, yüksek not verdiği dersleri opsiyonel alabilir
				// Max 40 kredi şartı ile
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

					// Bir önceki sınıfın bilgilerini al
					var sonIkiDonemBilgileri = GetSonIkiDonemSiniflari(user.Id);
					string? oncekiSinifDonemTekrar = null;
					if (sonIkiDonemBilgileri.Count == 2)
					{
						oncekiSinifDonemTekrar = sonIkiDonemBilgileri[1];
					}
					if (string.IsNullOrEmpty(oncekiSinifDonemTekrar))
					{
						var mevcutSinifNumarasi = ParseSinif(user.Sinif);
						if (mevcutSinifNumarasi > 1)
						{
							oncekiSinifDonemTekrar = $"{mevcutSinifNumarasi - 1}. Sınıf";
						}
					}

					// FF ve DD dersleri zorunlu kontrolü
					if (!string.IsNullOrEmpty(oncekiSinifDonemTekrar))
					{
						var oncekiSinifFFVeDDKayitlari = await _context.OgrenciDersKayitlari
							.Where(k => k.StudentId == user.Id && 
							           (k.HarfNotu == "FF" || k.HarfNotu == "DD"))
							.ToListAsync();

						var oncekiSinifFFVeDDDersProgramiIds = oncekiSinifFFVeDDKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
						var oncekiSinifFFVeDDDersProgramlari = await _context.DersProgramlari
							.Where(d => oncekiSinifFFVeDDDersProgramiIds.Contains(d.Id) &&
							           d.Sinif == oncekiSinifDonemTekrar &&
							           d.Bolum == user.Bolum &&
							           d.Donem == hedefDonem)
							.ToListAsync();

						var oncekiSinifFFVeDDDersAdlari = oncekiSinifFFVeDDKayitlari
							.Where(k => oncekiSinifFFVeDDDersProgramlari.Any(d => d.Id == k.DersProgramiId) &&
							           !(k.AkademikYil == hedefYil && k.Donem == hedefDonem))
							.GroupBy(k => oncekiSinifFFVeDDDersProgramlari.First(d => d.Id == k.DersProgramiId).DersAdi)
							.Select(g => g.OrderByDescending(k => k.KayitTarihi).First())
							.Select(k => oncekiSinifFFVeDDDersProgramlari.First(d => d.Id == k.DersProgramiId).DersAdi)
							.ToHashSet(StringComparer.OrdinalIgnoreCase);

						var zorunluFFVeDDDersleri = oncekiSinifFFVeDDDersProgramlari
							.Where(d => oncekiSinifFFVeDDDersAdlari.Contains(d.DersAdi))
							.ToList();

						// FF ve DD derslerinden seçilmemiş olanları kontrol et
						var secilmeyenFFVeDDDersleri = zorunluFFVeDDDersleri
							.Where(d => !tumSecilenIdsDonemTekrar.Contains(d.Id))
							.ToList();

						if (secilmeyenFFVeDDDersleri.Any())
						{
							var eksikDersler = string.Join(", ", secilmeyenFFVeDDDersleri.Select(d => d.DersAdi));
							TempData["Error"] = $"Sınıf tekrarı yapmanız gerektiği için FF ve DD aldığınız dersleri zorunlu olarak seçmelisiniz. Seçilmemiş FF/DD dersleri: {eksikDersler}";
							TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
							TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
							TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
							return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
						}

						// Max 40 kredi kontrolü
						var sinifTekrariToplamKredi = secilenDerslerDonemTekrar.Sum(d => d.Kredi);
						if (sinifTekrariToplamKredi > 40)
						{
							TempData["Error"] = $"Sınıf tekrarı yapmanız gerektiği için maksimum 40 kredi ders alabilirsiniz. Seçtiğiniz toplam kredi: {sinifTekrariToplamKredi}";
							TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
							TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
							TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
							return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
						}
					}
				}
			}

			// ÖNEMLİ: selectedAlttanDersIds null kontrolünü EN BAŞTA yap
			var sinifNumarasi = ParseSinif(user.Sinif);
			var zorunluSecmeliSayisi = sinifNumarasi >= 3 ? 3 : 0;

			// AGNO ve alttan ders kontrolü
			var agno = CalculateAGNO(user.Id);
			var tumAlttanDersler = await GetAlttanDersler(user.Id);
			
			// FF derslerin ders programı bilgilerini getir (tüm alttan dersler için)
			var alttanDersProgramiIds = tumAlttanDersler.Select(k => k.DersProgramiId).Distinct().ToList();
			var alttanDersProgramlari = await _context.DersProgramlari
				.Where(d => alttanDersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var alttanDersMap = alttanDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// ÖNEMLİ: Eğer kullanıcı alttan dersini seçmişse (selectedAlttanDersIds.Count > 0), 
			// zorunlu derslerle birlikte kaydedebilmeli, hiçbir kontrol yapma
			// Bu dönem için zaten kayıtlı alttan ders varsa da kontrol yapma
			var buDonemKayitliAlttanDersVarMi = await _context.OgrenciDersKayitlari
				.AnyAsync(k => k.StudentId == user.Id && 
				              k.AkademikYil == hedefYil && 
				              k.Donem == hedefDonem &&
				              k.IsAlttan == true);
			
			// ÖNEMLİ: Eğer alttan ders seçildiyse VEYA bu dönem kayıtlıysa, kontrolü TAMAMEN ATLA
			// Kullanıcı alttan dersini seçmişse, zorunlu derslerle birlikte kaydedebilmeli
			// ÖNEMLİ: Bu kontrolü EN BAŞTA yap, diğer kontrollerden önce
			
			// ÖNEMLİ: FF'li dersleri almadan normal dönem derslerini seçemez
			// ÖNEMLİ: Eğer öğrencinin FF'li dersleri varsa, önce onları seçmesi zorunlu
			var alttanDersSecildiMi = selectedAlttanDersIds != null && selectedAlttanDersIds.Count > 0;
			
			// Sadece hedef döneme ait FF dersleri kontrol et
			var hedefDonemAlttanDersler = tumAlttanDersler
				.Where(k => alttanDersMap.ContainsKey(k.DersProgramiId) && 
				           alttanDersMap[k.DersProgramiId].Donem == hedefDonem &&
				           !(k.AkademikYil == hedefYil && k.Donem == hedefDonem)) // FF dersin kayıt yılı ve dönemi hedef yıl ve dönemle aynıysa gözükmemeli
				.ToList();
			
			// Eğer hedef döneme ait FF dersleri varsa
			if (hedefDonemAlttanDersler.Any())
			{
				// FF dersleri seçilmemişse VE bu dönem kayıtlı değilse
				if (!alttanDersSecildiMi && !buDonemKayitliAlttanDersVarMi)
				{
					// Normal dönem dersleri seçilmişse hata ver - FF'leri almadan normal ders seçilemez
					if (selectedDersIds != null && selectedDersIds.Count > 0)
					{
						var donemAd = hedefDonem == 1 ? "Güz" : "Bahar";
						var ffDersIsimleri = string.Join(", ", hedefDonemAlttanDersler
							.Select(k => alttanDersMap.ContainsKey(k.DersProgramiId) ? alttanDersMap[k.DersProgramiId].DersAdi : "Bilinmeyen Ders")
							.Distinct());
						
						TempData["Error"] = $"⚠️ Bu dönem ({donemAd}) için FF aldığınız dersleriniz bulunmaktadır. Önce FF'li derslerinizi seçmelisiniz, sonra normal dönem derslerinizi seçebilirsiniz. FF'li dersler: {ffDersIsimleri}";
						// Seçilen dersleri koruyarak DersAlma sayfasına yönlendir
						TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
						TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
						TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
						return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
					}
				}
			}
			
			// Seçilen alttan derslerin dönem kontrolü
			if (selectedAlttanDersIds != null && selectedAlttanDersIds.Any())
			{
				var secilenAlttanDersler = await _context.DersProgramlari
					.Where(d => selectedAlttanDersIds.Contains(d.Id))
					.ToListAsync();
				
				// FF derslerin orijinal dönemlerini kontrol et
				foreach (var secilenAlttan in secilenAlttanDersler)
				{
					// Bu dersin FF olduğu kaydı bul
					var ffKayit = tumAlttanDersler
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

			// ÖNEMLİ: Öğrenci sadece kendi sınıfının derslerini seçebilmeli (üstten dersler ve alttan dersler hariç)
			// Normal dersler öğrencinin sınıfına ait olmalı
			// Alttan dersler (FF dersler) önceki sınıflardan alınabilir, bu yüzden sınıf kontrolünden muaf
			var yanlisSinifDersleri = secilenDersler
				.Where(d => !selectedUsttenDersIds.Contains(d.Id) && // Üstten dersler hariç
				           !selectedAlttanDersIds.Contains(d.Id) && // Alttan dersler hariç (FF dersler önceki sınıflardan alınabilir)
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
			// ÖNEMLİ: Sınıf tekrarı yapan öğrenci için bir önceki sınıfın zorunlu derslerini kontrol et
			var mufredatDersleri = GetMufredatDersleri();
			var zorunluDerslerSinifi = user.Sinif;
			if (donemTekrarGerekli && !caprazaKaldiMi)
			{
				// Sınıf tekrarı yapan öğrenci için bir önceki sınıfın zorunlu derslerini kontrol et
				var sonIkiDonemBilgileri = GetSonIkiDonemSiniflari(user.Id);
				if (sonIkiDonemBilgileri.Count == 2)
				{
					zorunluDerslerSinifi = sonIkiDonemBilgileri[1];
				}
				else
				{
					var mevcutSinifNumarasi = ParseSinif(user.Sinif);
					if (mevcutSinifNumarasi > 1)
					{
						zorunluDerslerSinifi = $"{mevcutSinifNumarasi - 1}. Sınıf";
					}
				}
			}
			
			var zorunluDersler = await _context.DersProgramlari
				.Where(d => d.Bolum == user.Bolum && 
				           d.Sinif == zorunluDerslerSinifi && 
				           d.Donem == hedefDonem &&
				           !d.IsSecmeli &&
				           mufredatDersleri.ContainsKey(zorunluDerslerSinifi) && 
				           mufredatDersleri[zorunluDerslerSinifi].Contains(d.DersAdi))
				.ToListAsync();

			// Eski dummy dersleri filtrele ve duplicate'leri kaldır
			// ÖNEMLİ: Veritabanındaki Donem değeri artık doğru, bu yüzden d.Donem == hedefDonem kontrolü yeterli
			// Ekstra güvenlik için IsDersDonemeUygun kontrolü de yapıyoruz
			var zorunluDerslerSinifiNumarasi = zorunluDerslerSinifi == "1. Sınıf" ? 1 : zorunluDerslerSinifi == "2. Sınıf" ? 2 : zorunluDerslerSinifi == "3. Sınıf" ? 3 : 4;
			zorunluDersler = zorunluDersler
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase) &&
				           // ÖNEMLİ: Veritabanındaki Donem değeri artık doğru, bu yüzden direkt kontrol edebiliriz
				           d.Donem == hedefDonem &&
				           // Ekstra güvenlik için ders adına göre de kontrol ediyoruz
				           IsDersDonemeUygun(d.DersAdi, hedefDonem, zorunluDerslerSinifiNumarasi))
				.GroupBy(d => d.DersAdi)
				.Select(g => g.First()) // Aynı ders adından sadece birini al
				.ToList();
			
			// ÖNEMLİ: Sınıf tekrarı yapan öğrenci için zorunlu dersler kontrolü sadece FF ve DD dersleri için yapılmalı
			// Geçtiği dersler (BA, BB, CB, CC, DC) listede görünecek ama zorunlu olmayacak (opsiyonel)
			// Bu kontrolü POST action'da yapacağız, burada sadece zorunlu dersler listesini hazırlıyoruz

			// Seçilen derslerde de duplicate kontrolü yap
			// ÖNEMLİ: Alttan ve üstten dersler zorunlu dersler kontrolünden hariç tutulmalı
			var secilenNormalDersler = secilenDersler
				.Where(d => !selectedAlttanDersIds.Contains(d.Id) && !selectedUsttenDersIds.Contains(d.Id))
				.GroupBy(d => d.DersAdi)
				.Select(g => g.First())
				.ToList();

			// Zorunlu dersler kontrolü - sadece normal dersler (alttan ve üstten dersler hariç)
			// ÖNEMLİ: Sınıf tekrarı yapan öğrenci için sadece FF ve DD dersleri zorunlu
			// Geçtiği dersler (BA, BB, CB, CC, DC) opsiyonel, zorunlu dersler kontrolünden hariç
			var zorunluDerslerKontrol = zorunluDersler;
			if (donemTekrarGerekli && !caprazaKaldiMi)
			{
				// Sınıf tekrarı yapan öğrenci için sadece FF ve DD derslerini zorunlu olarak kontrol et
				var oncekiSinifDonemTekrar = zorunluDerslerSinifi;
				var oncekiSinifFFVeDDKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id && 
					           (k.HarfNotu == "FF" || k.HarfNotu == "DD"))
					.ToListAsync();
				
				var oncekiSinifFFVeDDDersProgramiIds = oncekiSinifFFVeDDKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
				var oncekiSinifFFVeDDDersProgramlari = await _context.DersProgramlari
					.Where(d => oncekiSinifFFVeDDDersProgramiIds.Contains(d.Id) &&
					           d.Sinif == oncekiSinifDonemTekrar &&
					           d.Bolum == user.Bolum &&
					           d.Donem == hedefDonem)
					.ToListAsync();
				
				var oncekiSinifFFVeDDDersAdlari = oncekiSinifFFVeDDKayitlari
					.Where(k => oncekiSinifFFVeDDDersProgramlari.Any(d => d.Id == k.DersProgramiId) &&
					           !(k.AkademikYil == hedefYil && k.Donem == hedefDonem))
					.GroupBy(k => oncekiSinifFFVeDDDersProgramlari.First(d => d.Id == k.DersProgramiId).DersAdi)
					.Select(g => g.OrderByDescending(k => k.KayitTarihi).First())
					.Select(k => oncekiSinifFFVeDDDersProgramlari.First(d => d.Id == k.DersProgramiId).DersAdi)
					.ToHashSet(StringComparer.OrdinalIgnoreCase);
				
				// Sadece FF ve DD derslerini zorunlu olarak kontrol et
				zorunluDerslerKontrol = zorunluDersler
					.Where(d => oncekiSinifFFVeDDDersAdlari.Contains(d.DersAdi))
					.ToList();
			}
			
			var secilenZorunluDersler = secilenNormalDersler.Where(d => zorunluDerslerKontrol.Any(z => z.DersAdi == d.DersAdi)).ToList();

			// ÖNEMLİ: Zorunlu ders kontrolü kaldırıldı - öğrenci dönemin bütün zorunlu derslerini seçmek zorunda değil
			// Seçmediği zorunlu dersler sonraki dönemlerde "alttan ders" olarak gösterilecek
			// Sadece sınıf tekrarı yapan öğrenciler için FF/DD dersleri zorunlu kontrolü yapılacak
			// (Bu kontrol yukarıda zaten yapılıyor - zorunluDerslerKontrol sadece FF/DD derslerini içeriyor)
			
			// Sınıf tekrarı yapan öğrenciler için FF/DD dersleri kontrolü
			if (donemTekrarGerekli && zorunluDerslerKontrol.Any())
			{
				// Sadece FF/DD derslerini kontrol et
				var secilmeyenFFDDDersler = zorunluDerslerKontrol.Where(z => !secilenNormalDersler.Any(s => s.DersAdi == z.DersAdi)).Select(z => z.DersAdi).ToList();
				if (secilmeyenFFDDDersler.Any())
				{
					TempData["Error"] = $"Sınıf tekrarı yaptığınız için FF/DD aldığınız dersleri seçmelisiniz. Seçilmeyen FF/DD dersler: {string.Join(", ", secilmeyenFFDDDersler)}";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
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

				// Her seçmeli ders grubundan en az bir ders seçilmesi zorunlu
				if (secilenGrupDersleri.Count == 0)
				{
					var grupAdi = grupDersleri.First().DersAdi; // İlk dersin adını al (grup adı için)
					// Grup adını bulmak için daha iyi bir yol bulabiliriz, şimdilik ilk dersin adını kullanıyoruz
					var grupDersIsimleri = string.Join(" veya ", grupDersleri.Select(d => d.DersAdi));
					TempData["Error"] = $"Her seçmeli ders grubundan bir ders seçmelisiniz. {grupDersIsimleri} derslerinden birini seçmelisiniz.";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}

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

			// 1. ve 2. sınıf için: Sadece zorunlu dersler = 30 kredi
			// ÖNEMLİ: Alttan ders alan öğrenciler için bu kontrol yapılmamalı
			if ((sinifNumarasi == 1 || sinifNumarasi == 2) && !selectedAlttanDersIds.Any())
			{
				if (zorunluDerslerKredi != 30)
				{
					TempData["Error"] = $"{sinifNumarasi}. sınıf öğrencileri için zorunlu derslerin toplam kredisi 30 olmalıdır. Şu an: {zorunluDerslerKredi} kredi.";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}
			// 3. ve 4. sınıf için: Zorunlu + seçmeli = 30 kredi
			// ÖNEMLİ: Alttan ders alan öğrenciler için bu kontrol yapılmamalı
			else if ((sinifNumarasi == 3 || sinifNumarasi == 4) && !selectedAlttanDersIds.Any())
			{
				if (normalDerslerKredi != 30)
				{
					TempData["Error"] = $"{sinifNumarasi}. sınıf öğrencileri için zorunlu + seçmeli derslerin toplam kredisi 30 olmalıdır. Şu an: {normalDerslerKredi} kredi (Zorunlu: {zorunluDerslerKredi}, Seçmeli: {secmeliDerslerKredi}).";
					SaveSelectedDersIds();
					return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
				}
			}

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

			// Normal dönem için 30 kredi kontrolü (üstten ders yoksa ve alttan ders yoksa)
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

			// ÖNEMLİ: Seçmeli ders kontrolü kaldırıldı - öğrenci istediği kadar seçmeli ders seçebilir
			// Kredisi yetmeyebilir veya risk alıp seçmeyebilir, bu durumda seçmediği dersler sonraki dönemlerde gösterilecek
			// var secmeliAdet = secilenDersler.Count(d => d.IsSecmeli && selectedDersIds.Contains(d.Id));
			// if (zorunluSecmeliSayisi > 0 && secmeliAdet != zorunluSecmeliSayisi)
			// {
			// 	TempData["Error"] = $"3. ve 4. sınıf öğrencileri dönemde tam {zorunluSecmeliSayisi} seçmeli ders seçmelidir. Şu an: {secmeliAdet}.";
			// 	SaveSelectedDersIds();
			// 	return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			// }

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

			// ZORUNLU DERSLER TAMAMLANDI KONTROLÜ - ÜSTTEN DERS İÇİN
			// Eğer öğrenci üstten ders seçmek istiyorsa, önce zorunlu derslerin veritabanında kayıtlı olması gerekir
			if (selectedUsttenDersIds != null && selectedUsttenDersIds.Any())
			{
				// Üstten ders alabilir mi kontrol et
				double agnoPost = CalculateAGNO(user.Id);
				int sinifNumarasiPost = user.Sinif == "1. Sınıf" ? 1 : user.Sinif == "2. Sınıf" ? 2 : user.Sinif == "3. Sınıf" ? 3 : 4;
				var tumAlttanDerslerPost = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == user.Id && k.HarfNotu == "FF")
					.ToListAsync();
				bool usttenDersAlabilirPost = sinifNumarasiPost > 1 && agnoPost >= 2.50 && !tumAlttanDerslerPost.Any();
				
				if (usttenDersAlabilirPost)
				{
					// Zorunlu dersleri belirle
					var mufredatDersleriPost = GetMufredatDersleri();
					var zorunluDerslerDb = await _context.DersProgramlari
						.Where(d => d.Bolum == user.Bolum && 
						           d.Sinif == user.Sinif && 
						           d.Donem == hedefDonem &&
						           !d.IsSecmeli &&
						           mufredatDersleriPost.ContainsKey(user.Sinif) && 
						           mufredatDersleriPost[user.Sinif].Contains(d.DersAdi))
						.ToListAsync();
					
					// Eski dummy dersleri filtrele
					// sinifNumarasiPost zaten yukarıda tanımlı (satır 3045)
					zorunluDerslerDb = zorunluDerslerDb
						.Where(d => !d.DersAdi.StartsWith("Ders ") && 
						           !(d.DersAdi.Length <= 5 && System.Text.RegularExpressions.Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
						           IsDersDonemeUygun(d.DersAdi, hedefDonem, sinifNumarasiPost))
						.GroupBy(d => d.DersAdi)
						.Select(g => g.First())
						.ToList();
					
					if (zorunluDerslerDb.Any())
					{
						// Mevcut kayıtlarda zorunlu derslerin kayıtlı olup olmadığını kontrol et
						var mevcutZorunluDersIds = mevcutKayitlar
							.Where(k => !k.IsAlttan && !k.IsUstten) // Alttan ve üstten dersler hariç
							.Select(k => k.DersProgramiId)
							.ToHashSet();
						
						var zorunluDersIds = zorunluDerslerDb.Select(z => z.Id).ToHashSet();
						
						// Tüm zorunlu dersler mevcut kayıtlarda var mı?
						var tumZorunluDerslerKayitli = zorunluDersIds.All(id => mevcutZorunluDersIds.Contains(id));
						
						if (!tumZorunluDerslerKayitli)
						{
							TempData["Error"] = "Üstten ders seçimi yapabilmek için öncelikle kendi sınıfınızın zorunlu derslerini seçip KAYDETMENİZ gerekmektedir.";
							SaveSelectedDersIds();
							return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
						}
					}
				}
			}

			_context.OgrenciDersKayitlari.RemoveRange(mevcutKayitlar);

			// Alttan dersleri ekle
			foreach (var dersId in selectedAlttanDersIds)
			{
				var ders = secilenDersler.FirstOrDefault(d => d.Id == dersId);
				if (ders == null)
				{
					// Eğer seçilen dersler listesinde bulunamazsa, veritabanından tekrar getir
					ders = await _context.DersProgramlari.FirstOrDefaultAsync(d => d.Id == dersId);
					if (ders == null)
					{
						TempData["Error"] = $"Seçilen alttan ders bulunamadı (ID: {dersId}). Lütfen sayfayı yenileyip tekrar deneyin.";
						SaveSelectedDersIds();
						return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
					}
				}
				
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

			// AktifDonemler tablosunda bu (AkademikYil, Donem) kombinasyonu var mı kontrol et
			// Yoksa ekle (trigger'ın çalışması için gerekli)
			var aktifDonemVarMi = await _context.AktifDonemler
				.AnyAsync(ad => ad.AkademikYil == hedefYil && ad.Donem == hedefDonem);
			
			if (!aktifDonemVarMi)
			{
				var yeniAktifDonem = new AktifDonem
				{
					AkademikYil = hedefYil,
					Donem = hedefDonem,
					Aktif = false,
					Durum = "Closed",
					OlusturmaTarihi = DateTime.UtcNow
				};
				_context.AktifDonemler.Add(yeniAktifDonem);
			}

			await _context.SaveChangesAsync();

			// Başarılı kayıt sonrasında TempData'dan seçim bilgilerini temizle (böylece mevcut kayıtlar gösterilsin)
			TempData.Remove("SelectedDersIds");
			TempData.Remove("SelectedAlttanDersIds");
			TempData.Remove("SelectedUsttenDersIds");
			
			TempData["Success"] = "Ders seçiminiz tamamlandı.";
			return RedirectToAction("DersAlma", new { donem = hedefDonem, akademikYil = hedefYil });
			}
			catch (Exception ex)
			{
				// Exception oluştuğunda user bilgilerini kullanarak hata mesajı göster
				// Eğer user null ise, login sayfasına yönlendir
				if (user == null)
				{
					TempData["Error"] = "Oturum bilgileriniz bulunamadı. Lütfen tekrar giriş yapın.";
					return RedirectToAction("Login", "Account");
				}
				
				// User varsa ama Bolum veya Sinif boşsa, otomatik doldur
				if (string.IsNullOrWhiteSpace(user.Bolum))
				{
					user.Bolum = "Bilgisayar Mühendisliği";
					try
					{
						await _userManager.UpdateAsync(user);
					}
					catch { }
				}
				
				if (string.IsNullOrWhiteSpace(user.Sinif))
				{
					user.Sinif = "1. Sınıf";
					try
					{
						await _userManager.UpdateAsync(user);
					}
					catch { }
				}
				
				// Detaylı hata mesajı - exception tipi ve stack trace'i de ekle
				var hataMesaji = $"Bir hata oluştu: {ex.GetType().Name} - {ex.Message}";
				if (ex.InnerException != null)
				{
					hataMesaji += $" | İç Hata: {ex.InnerException.Message}";
				}
				hataMesaji += $" | Lütfen admin ile iletişime geçin.";
				
				TempData["Error"] = hataMesaji;
				// Seçilen dersleri koruyarak DersAlma sayfasına yönlendir
				TempData["SelectedDersIds"] = string.Join(",", selectedDersIds ?? new List<int>());
				TempData["SelectedAlttanDersIds"] = string.Join(",", selectedAlttanDersIds ?? new List<int>());
				TempData["SelectedUsttenDersIds"] = string.Join(",", selectedUsttenDersIds ?? new List<int>());
				return RedirectToAction("DersAlma", new { donem = donem, akademikYil = akademikYil });
			}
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
				"İş Sağlığı ve Güvenliği I", "Seçmeli Tasarım I", "Mobil Programlama", "Bilgisayar Grafiği", "Mühendislik Ekonomisine Giriş"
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

		// Dönem bazında kümülatif AGNO hesaplama (her dönem için o döneme kadar olan tüm derslerden)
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
				.OrderBy(g => g.Key.AkademikYil)
				.ThenBy(g => g.Key.Donem)
				.ToList();

			var donemAGNOLari = new Dictionary<(int, int), double>();

			// Her dönem için kümülatif AGNO hesapla (o döneme kadar olan tüm derslerden)
			foreach (var donemGrup in donemGruplari)
			{
				var donemTarihi = new { donemGrup.Key.AkademikYil, donemGrup.Key.Donem };
				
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

				// Kümülatif AGNO hesapla (bu döneme kadar olan tüm derslerden)
				var kumulatifAGNO = toplamKredi > 0 ? Math.Round(toplamPuan / toplamKredi, 2, MidpointRounding.AwayFromZero) : 0.0;
				donemAGNOLari[(donemGrup.Key.AkademikYil, donemGrup.Key.Donem)] = kumulatifAGNO;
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
		// ÖNEMLİ: Eğer öğrenci aynı dersi sonradan geçmişse (FF'den sonra aynı ders için FF olmayan bir kayıt varsa), o FF kaydını sayma
		private async Task<List<OgrenciDersKaydi>> GetAlttanDersler(string studentId)
		{
			// Tüm FF kayıtlarını getir
			var tumFFKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && k.HarfNotu == "FF")
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ToListAsync();
			
			if (!tumFFKayitlari.Any())
				return tumFFKayitlari;
			
			// FF kayıtlarının ders programı bilgilerini getir
			var ffDersProgramiIds = tumFFKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
			var ffDersProgramlari = await _context.DersProgramlari
				.Where(d => ffDersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var ffDersMap = ffDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// Öğrencinin tüm ders kayıtlarını getir (FF olmayanlar dahil) - ders programı bilgileriyle birlikte
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "FF")
				.ToListAsync();
			
			// Tüm kayıtların ders programı bilgilerini getir
			var tumKayitDersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var tumKayitDersProgramlari = await _context.DersProgramlari
				.Where(d => tumKayitDersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var tumKayitDersMap = tumKayitDersProgramlari.ToDictionary(d => d.Id, d => d);
			
			// FF kayıtlarını filtrele: Eğer aynı ders için sonradan geçilmiş bir kayıt varsa, o FF kaydını sayma
			var gecerliFFKayitlari = new List<OgrenciDersKaydi>();
			foreach (var ffKayit in tumFFKayitlari)
			{
				if (!ffDersMap.ContainsKey(ffKayit.DersProgramiId))
				{
					// Ders programı bulunamadı, FF kaydını ekle (güvenli tarafta kal)
					gecerliFFKayitlari.Add(ffKayit);
					continue;
				}
				
				var ffDers = ffDersMap[ffKayit.DersProgramiId];
				
				// Bu ders için sonradan geçilmiş bir kayıt var mı kontrol et
				// Aynı ders adına sahip ve FF olmayan bir kayıt varsa, bu FF kaydını sayma
				var sonradanGecilmisMi = tumKayitlar.Any(k => 
				{
					if (!tumKayitDersMap.ContainsKey(k.DersProgramiId))
						return false;
					var ders = tumKayitDersMap[k.DersProgramiId];
					return ders.DersAdi == ffDers.DersAdi && k.HarfNotu != "FF";
				});
				
				// Eğer sonradan geçilmemişse, bu FF kaydını ekle
				if (!sonradanGecilmisMi)
				{
					gecerliFFKayitlari.Add(ffKayit);
				}
			}
			
			return gecerliFFKayitlari;
		}

		// Çapraza kalma kontrolü
		// Son 2 dönem FARKLI YILLARDA ve farklı sınıflarda ve her ikisinde de AGNO < 2.00 ise çapraza kalır
		// ÖNEMLİ: Aynı yıl içinde (Güz ve Bahar) AGNO < 2.00 ise → Sınıf Tekrarı (çapraza değil)
		private bool CheckCaprazaKalma(string studentId)
		{
			try
			{
				var donemTekrarGerekli = CheckDonemTekrar(studentId);
				if (!donemTekrarGerekli)
					return false;

				// Son 2 dönemin akademik yıl ve sınıf bilgilerini al
				var tumKayitlar = _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == studentId && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
					.ToList();

				if (tumKayitlar == null || tumKayitlar.Count < 2)
					return false;

				var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
				if (!dersProgramiIds.Any())
					return false;

				var dersProgramlari = _context.DersProgramlari
					.Where(d => dersProgramiIds.Contains(d.Id))
					.ToList();

				if (dersProgramlari == null || !dersProgramlari.Any())
					return false;

				var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

				// Dönemlere göre grupla
				var donemGruplari = tumKayitlar
					.Where(k => dersMap.ContainsKey(k.DersProgramiId))
					.GroupBy(k => new { k.AkademikYil, k.Donem })
					.OrderByDescending(g => g.Key.AkademikYil)
					.ThenByDescending(g => g.Key.Donem)
					.ToList();

				if (donemGruplari == null || donemGruplari.Count < 2)
					return false;

				// Son 2 dönemin bilgilerini al
				var sonDonem = donemGruplari[0];
				var oncekiDonem = donemGruplari[1];

				if (sonDonem == null || oncekiDonem == null)
					return false;

				// ÖNEMLİ: Aynı yıl içinde ise (Güz ve Bahar) → Sınıf Tekrarı, çapraza değil
				if (sonDonem.Key.AkademikYil == oncekiDonem.Key.AkademikYil)
				{
					// Aynı yıl içinde → Sınıf Tekrarı, çapraza değil
					return false;
				}

				// Farklı yıllarda → Sınıf bilgilerini kontrol et
				var sonIkiDonemSiniflari = GetSonIkiDonemSiniflari(studentId);
				if (sonIkiDonemSiniflari == null || sonIkiDonemSiniflari.Count != 2)
					return false;

				var sonDonemSinifi = sonIkiDonemSiniflari[0];
				var oncekiDonemSinifi = sonIkiDonemSiniflari[1];

				// Farklı yıllarda VE farklı sınıflarda iki dönem üst üste 2 altında → Çapraza kalır
				return !string.IsNullOrEmpty(sonDonemSinifi) && 
				       !string.IsNullOrEmpty(oncekiDonemSinifi) && 
				       sonDonemSinifi != oncekiDonemSinifi;
			}
			catch
			{
				// Hata durumunda güvenli tarafta kal - çapraza kalma yok
				return false;
			}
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
			try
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
		// ÖNEMLİ: Aynı sınıfta iki dönem üst üste 2 altında düşmüşse sınıf tekrarı yapmalı
		// GÜNCELLEME: Sınıf bilgisi dinamik hesaplandığı için (alttan ders alınca sınıf düşük çıkabilir),
		// sınıf eşitliği kontrolü yanıltıcı olabilir. Sadece AGNO < 2.00 kontrolü yeterli.
		if (sonIkiDonemKumulatifAGNO.Count == 2)
		{
			var herIkiDonemdeDusukMu = sonIkiDonemKumulatifAGNO[0] < 2.00 && sonIkiDonemKumulatifAGNO[1] < 2.00;
			
			if (herIkiDonemdeDusukMu)
			{
				return true; // İki dönem üst üste 2 altında -> Sınıf tekrarı
			}
		}

		return false;
	}
	catch
	{
		// Hata durumunda güvenli tarafta kal - dönem tekrarı yok
		return false;
	}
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

		// Dersin hedef döneme uygun olup olmadığını kontrol eden fonksiyon
		private bool IsDersDonemeUygun(string dersAdi, int hedefDonem, int sinifNumarasi = 0)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return false;
			
			var dersDonem = GetDonemFromDersAdi(dersAdi, sinifNumarasi);
			return dersDonem == hedefDonem;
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

			// 4. sınıf Bahar dersleri (8. Yarıyıl)
			var baharDersleri4Sinif = new[] { "Seçmeli Tasarım II", "Staj", "Bilgisayar Müh. Lab", "Bilgisayar Müh. Uygulamaları", "Bilgisayar Mühendisliği Lab", "Bilgisayar Mühendisliği Uygulamaları", "Seçmeli Ders VII", "Fakülte Teknik Seçmeli Ders", "Üniversite Seçmeli Ders IV", "Seçmeli Ders 7", "Seçmeli Ders 8", "Üniversite Seçmeli Ders 4" };
			if (sinifNumarasi == 4 && baharDersleri4Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.Contains(d, StringComparison.OrdinalIgnoreCase)))
				return 2; // Bahar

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
					"Seçmeli Ders V", "Seçmeli Ders VI", "Üniversite Seçmeli Ders III",
					// 8. Yarıyıl (Bahar) - Zorunlu
					"Seçmeli Tasarım II", "Staj", "Bilgisayar Müh. Lab", "Bilgisayar Müh. Uygulamaları",
					// 8. Yarıyıl (Bahar) - Seçmeli
					"Seçmeli Ders VII", "Fakülte Teknik Seçmeli Ders", "Üniversite Seçmeli Ders IV"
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


