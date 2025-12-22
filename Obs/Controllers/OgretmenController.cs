using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Obs.Data;
using Obs.Models;
using Obs.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace Obs.Controllers
{
	[Authorize(Roles = "Ogretmen")]
	public class OgretmenController : Controller
	{
		private readonly ApplicationDbContext _context;
		private readonly UserManager<ApplicationUser> _userManager;
		private readonly SistemTarihiService _sistemTarihiService;

		private const double AlLimit = 50.0; // Final notu 50'nin altında olan öğrenciler direkt FF alır

		public OgretmenController(ApplicationDbContext context, UserManager<ApplicationUser> userManager, SistemTarihiService sistemTarihiService)
		{
			_context = context;
			_userManager = userManager;
			_sistemTarihiService = sistemTarihiService;
		}

		public async Task<IActionResult> Index()
		{
			try
			{
				var user = await _userManager.GetUserAsync(User);
				if (user == null)
				{
					return RedirectToAction("Login", "Account");
				}

				// Aktif akademik yıl ve dönemi belirle
				var (mevcutYil, mevcutDonem) = await GetAktifDonemAsync();

				// ÖNEMLİ: Admin tarafından bu öğretmene atanan TÜM dersleri çek
				// Sınıf kontrolü yapmadan, sadece öğretmen ID'sine göre dersleri göster
				var ogretmenDersleri = await _context.DersProgramlari
					.Where(d => d.OgretmenId == user.Id)
					.ToListAsync();

				// Müfredat bilgilerini al (kredi ve seçmeli bilgisi için)
				var krediHaritasi = DefaultKrediHaritasi();
				
				// Her ders için müfredat bilgilerini güncelle
				foreach (var ders in ogretmenDersleri)
				{
					// Dersin sınıfını kullanarak kredi bilgisini müfredattan al (varsa)
					if (!string.IsNullOrEmpty(ders.Sinif) && krediHaritasi.ContainsKey(ders.Sinif) && krediHaritasi[ders.Sinif].ContainsKey(ders.DersAdi))
					{
						ders.Kredi = krediHaritasi[ders.Sinif][ders.DersAdi];
					}
					
					// Seçmeli bilgisini güncelle
					if (string.IsNullOrEmpty(ders.DersAdi))
						continue;
						
					ders.IsSecmeli = ders.DersAdi.Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) || 
					                 ders.DersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase);
				}
				
				// Duplicate'leri kaldır (aynı ders adı ve dönem kombinasyonu)
				// ÖNEMLİ: Öğretmenin kendi dersini öncelikli olarak seç (DersNotlari action'ı için doğru ID'yi kullanmak için)
				var dersGruplari = ogretmenDersleri
					.GroupBy(d => new { d.DersAdi, d.Donem })
					.Select(g => g
						.OrderByDescending(d => d.OgretmenId == user.Id) // Önce öğretmenin kendi dersini seç
						.ThenByDescending(d => d.Id > 0) // Sonra geçerli ID'ye sahip dersleri seç
						.First())
					.OrderBy(d => d.Donem)
					.ThenBy(d => d.DersAdi)
					.ToList();
				
				// Filtrelenmiş dersler listesini de oluştur (öğrenci sayısı hesaplama için)
				var filtrelenmisDersler = ogretmenDersleri;

				// Tüm öğrencileri getir ve ders alma işlemini tamamlamış olanları belirle
				var tumOgrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
				var tamamlamisOgrenciIds = new HashSet<string>();
				
				// Müfredat derslerini al (DefaultKrediHaritasi'ndan) - ders alma tamamlama kontrolü için
				// krediHaritasi zaten yukarıda tanımlı, tekrar kullan
				var mufredatDersleriForCheck = krediHaritasi.ToDictionary(
					kvp => kvp.Key,
					kvp => new HashSet<string>(kvp.Value.Keys, StringComparer.OrdinalIgnoreCase)
				);

				foreach (var ogrenci in tumOgrenciler)
				{
					if (ogrenci == null || string.IsNullOrEmpty(ogrenci.Sinif) || string.IsNullOrEmpty(ogrenci.Bolum))
						continue;

					// Bu öğrencinin aktif dönem için kayıtlarını al
					var ogrenciKayitlari = await _context.OgrenciDersKayitlari
						.Where(k => k.StudentId == ogrenci.Id && 
						           k.AkademikYil == mevcutYil && 
						           k.Donem == mevcutDonem)
						.ToListAsync();

					if (!ogrenciKayitlari.Any())
						continue; // Hiç kayıt yok

					// Öğrencinin sınıfına göre zorunlu dersleri bul
					if (!mufredatDersleriForCheck.ContainsKey(ogrenci.Sinif))
						continue;

					var zorunluDersler = await _context.DersProgramlari
						.Where(d => d.Bolum == ogrenci.Bolum && 
						           d.Sinif == ogrenci.Sinif && 
						           d.Donem == mevcutDonem &&
						           !d.IsSecmeli &&
						           mufredatDersleriForCheck[ogrenci.Sinif].Contains(d.DersAdi))
						.ToListAsync();

					// Eski dummy dersleri filtrele
					zorunluDersler = zorunluDersler
						.Where(d => !d.DersAdi.StartsWith("Ders ") && 
						           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
						           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
						.ToList();

					// Öğrencinin aldığı derslerin ID'lerini al
					var alinanDersIds = ogrenciKayitlari.Select(k => k.DersProgramiId).ToHashSet();

					// Tüm zorunlu dersleri almış mı kontrol et
					var tumZorunluAlinmis = zorunluDersler.All(z => alinanDersIds.Contains(z.Id));

					if (!tumZorunluAlinmis)
						continue; // Tüm zorunlu dersleri almamış

					// Kredi kontrolü
					var ogrenciSinifNumarasi = ParseSinif(ogrenci.Sinif);
					var zorunluKredi = ogrenciKayitlari
						.Where(k => zorunluDersler.Any(z => z.Id == k.DersProgramiId))
						.Sum(k => k.Kredi);

					var secmeliKredi = ogrenciKayitlari
						.Where(k => !zorunluDersler.Any(z => z.Id == k.DersProgramiId))
						.Sum(k => k.Kredi);

					var toplamKredi = zorunluKredi + secmeliKredi;

					// 1-2. sınıf: Sadece zorunlu dersler = 30 kredi
					if (ogrenciSinifNumarasi == 1 || ogrenciSinifNumarasi == 2)
					{
						if (zorunluKredi == 30)
						{
							tamamlamisOgrenciIds.Add(ogrenci.Id);
						}
					}
					// 3-4. sınıf: Zorunlu + seçmeli = 30 kredi
					else if (ogrenciSinifNumarasi == 3 || ogrenciSinifNumarasi == 4)
					{
						if (toplamKredi == 30 && secmeliKredi >= 9) // En az 3 seçmeli ders (3x3=9 kredi)
						{
							tamamlamisOgrenciIds.Add(ogrenci.Id);
						}
					}
				}

				// Her ders için öğrenci sayısını hesapla - SADECE DERS ALMA İŞLEMİNİ TAMAMLAYAN ÖĞRENCİLER
				var dersler = new List<object>();
				var tumDersProgramiIds = new List<int>(); // Tüm derslerin DersProgramiId'lerini topla

				foreach (var ders in dersGruplari)
				{
					// Bu ders adına sahip tüm DersProgramiId'lerini bul (Donem kontrolü yapmadan, öğretmen ID'sine bakmadan)
					// ÖNEMLİ: AdminController'daki mantıkla aynı - ders adına göre tüm ID'leri bul
					var dersProgramiIds = new List<int>();
					
					// ÖNEMLİ: Öğretmenin kendi dersinin ID'sini öncelikli olarak ekle (DersNotlari action'ı için)
					// Veritabanında bu ders adına sahip tüm dersleri bul
					var dbDersler = await _context.DersProgramlari
						.Where(dp => dp.DersAdi == ders.DersAdi && 
						            dp.Sinif == ders.Sinif && 
						            dp.Bolum == ders.Bolum)
						.OrderByDescending(dp => dp.OgretmenId == user.Id) // Önce öğretmenin kendi dersini seç
						.ThenByDescending(dp => dp.Id > 0) // Sonra geçerli ID'ye sahip dersleri seç
						.Select(dp => dp.Id)
						.ToListAsync();
					
					// Öğretmenin kendi dersinin ID'sini öncelikli olarak ekle
					if (dbDersler.Any())
					{
						dersProgramiIds.Add(dbDersler.First()); // Öğretmenin kendi dersinin ID'si
						dersProgramiIds.AddRange(dbDersler.Skip(1)); // Diğer derslerin ID'leri
					}
					else if (ders.Id > 0)
					{
						// Eğer veritabanında ders bulunamazsa, mevcut dersin ID'sini kullan
						dersProgramiIds.Add(ders.Id);
					}
					
					dersProgramiIds = dersProgramiIds.Distinct().ToList();

					tumDersProgramiIds.AddRange(dersProgramiIds);

					// Bu derse kayıtlı tüm öğrencileri say (AdminController'daki mantıkla aynı)
					// ÖNEMLİ: tamamlamisOgrenciIds kontrolünü kaldırdık çünkü bu kontrol çok katı
					// Öğrenci sayısı, öğrenciler ders alma işlemini yapıp dersi kaydettiyse ona göre artıyor
					var toplamOgrenciSayisi = 0;
					if (dersProgramiIds.Any())
					{
						toplamOgrenciSayisi = await _context.OgrenciDersKayitlari
							.Where(k => dersProgramiIds.Contains(k.DersProgramiId) && 
							           k.AkademikYil == mevcutYil && 
							           k.Donem == mevcutDonem)
							.Select(k => k.StudentId)
							.Distinct()
							.CountAsync();
					}

					// ÖNEMLİ: Öğretmenin kendi dersini kullan (DersNotlari action'ı için doğru ID'yi kullanmak için)
					// Öğretmenin kendi dersini veritabanından al (ID'nin geçerli olduğundan emin olmak için)
					DersProgrami kullanilacakDers = ders;
					if (dersProgramiIds.Any())
					{
						// Öğretmenin kendi dersini veritabanından al
						var ogretmeninDersi = await _context.DersProgramlari
							.FirstOrDefaultAsync(dp => dersProgramiIds.Contains(dp.Id) && dp.OgretmenId == user.Id);
						if (ogretmeninDersi != null && ogretmeninDersi.Id > 0)
						{
							kullanilacakDers = ogretmeninDersi;
						}
						else if (ders.Id > 0 && ders.OgretmenId == user.Id)
						{
							// Eğer öğretmenin kendi dersi bulunamazsa, mevcut ders objesini kullan
							kullanilacakDers = ders;
						}
					}
					
					// ID geçerli değilse bu dersi atla
					if (kullanilacakDers.Id <= 0)
					{
						continue;
					}
					
					dersler.Add(new
					{
						Ders = kullanilacakDers,
						OgrenciSayisi = toplamOgrenciSayisi
					});
				}

				// Öğretmenin verdiği tüm derslere kayıtlı benzersiz öğrenci sayısını hesapla
				var toplamBenzersizOgrenciSayisi = await _context.OgrenciDersKayitlari
					.Where(k => tumDersProgramiIds.Contains(k.DersProgramiId) && 
					           k.AkademikYil == mevcutYil && 
					           k.Donem == mevcutDonem)
					.Select(k => k.StudentId)
					.Distinct()
					.CountAsync();

				// Sınav sonuç açıklama bildirimlerini kontrol et
				var sinavBildirimleri = await GetSinavBildirimleriAsync(user.Id, mevcutYil, mevcutDonem);

				ViewBag.Dersler = dersler;
				ViewBag.ToplamBenzersizOgrenciSayisi = toplamBenzersizOgrenciSayisi;
				ViewBag.SinavBildirimleri = sinavBildirimleri;
				return View();
			}
			catch (Exception ex)
			{
				// Hata loglama - detaylı bilgi
				var errorMessage = $"Öğretmen paneli yüklenirken hata: {ex.Message}";
				if (ex.InnerException != null)
				{
					errorMessage += $" | İç Hata: {ex.InnerException.Message}";
				}
				errorMessage += $" | Tip: {ex.GetType().Name}";
				
				// TempData'ya hata mesajını kaydet
				TempData["Error"] = errorMessage;
				
				// Development modunda exception'ı tekrar fırlat ki detaylı hata görünsün
				// Production'da Login sayfasına yönlendir
				var env = HttpContext.RequestServices.GetService<Microsoft.Extensions.Hosting.IHostEnvironment>();
				if (env?.IsDevelopment() == true)
				{
					// Development modunda exception'ı tekrar fırlat
					throw;
				}
				
				// Production'da Login sayfasına yönlendir
				return RedirectToAction("Login", "Account");
			}
		}

		// Sınav sonuç açıklama bildirimlerini getir
		private async Task<List<object>> GetSinavBildirimleriAsync(string ogretmenId, int akademikYil, int donem)
		{
			var bildirimler = new List<object>();
			var sistemTarihi = await _sistemTarihiService.GetSistemTarihiAsync();

			// ÖNEMLİ: Admin tarafından bu öğretmene atanan TÜM dersleri çek
			// Sınıf kontrolü yapmadan, sadece öğretmen ID'sine göre dersleri göster
			var ogretmenDersleri = await _context.DersProgramlari
				.Where(d => d.OgretmenId == ogretmenId && d.Donem == donem)
				.ToListAsync();

			// Duplicate'leri kaldır (aynı ders adı)
			var dersGruplari = ogretmenDersleri
				.GroupBy(d => d.DersAdi)
				.Select(g => g.First())
				.ToList();

			foreach (var ders in dersGruplari)
			{
				// Bu ders adına sahip tüm DersProgramiId'lerini bul
				var dersProgramiIds = new List<int>();
				
				// Veritabanında bu ders adına sahip tüm dersleri bul
				var dbDersler = await _context.DersProgramlari
					.Where(dp => dp.DersAdi == ders.DersAdi && 
					            dp.OgretmenId == ogretmenId &&
					            dp.Donem == donem)
					.Select(dp => dp.Id)
					.ToListAsync();
				dersProgramiIds.AddRange(dbDersler);
				
				if (!dersProgramiIds.Any())
					continue; // Bu ders için veritabanında kayıt yok

				// Bu ders adı için tüm sınav tarihlerini getir (tüm DersProgramiId'ler için)
				var sinavTarihleri = await _context.SinavTarihleri
					.Where(s => dersProgramiIds.Contains(s.DersProgramiId))
					.ToListAsync();

				// Vize sınavı kontrolü
				var vizeTarihi = sinavTarihleri.FirstOrDefault(s => s.SinavTipi == "Vize");
				if (vizeTarihi != null)
				{
					var vizeSonTarih = vizeTarihi.Tarih.Date;
					var sonucAciklamaTarihi = vizeSonTarih.AddDays(7);
					var kalanGun = (sonucAciklamaTarihi - sistemTarihi.Date).Days;

					// Bu ders için öğrenci kayıtlarını kontrol et - vize notları girilmiş mi?
					// Tüm DersProgramiId'ler için kontrol et
					var tumOgrenciKayitlari = await _context.OgrenciDersKayitlari
						.Where(k => dersProgramiIds.Contains(k.DersProgramiId) && 
						           k.AkademikYil == akademikYil && 
						           k.Donem == donem)
						.ToListAsync();

					// Öğrenci bazında gruplama yap - aynı öğrenci için birden fazla kayıt varsa, not girilmiş olanı öncelikli seç
					var ogrenciKayitlari = tumOgrenciKayitlari
						.GroupBy(k => k.StudentId)
						.Select(g => g
							.OrderByDescending(k => k.VizeNot.HasValue) // Önce not girilmiş kayıtlar
							.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
							.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
							.First())
						.ToList();

					var notGirilmeyenSayisi = ogrenciKayitlari.Count(k => !k.VizeNot.HasValue);

					if (sistemTarihi.Date >= vizeSonTarih && notGirilmeyenSayisi > 0)
					{
						if (kalanGun > 0)
						{
							bildirimler.Add(new
							{
								DersId = ders.Id,
								DersAdi = ders.DersAdi,
								SinavTipi = "Vize",
								SinavTarihi = vizeSonTarih,
								KalanGun = kalanGun,
								Mesaj = kalanGun == 1 
									? $"⚠️ {ders.DersAdi} dersi için Vize sınav sonuçlarını açıklamak için son 1 gününüz kaldı! ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)"
									: $"⚠️ {ders.DersAdi} dersi için Vize sınav sonuçlarını açıklamak için {kalanGun} gününüz kaldı. ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)",
								Renk = kalanGun <= 2 ? "#ff3366" : "#ff9900",
								NotGirilmeyenSayisi = notGirilmeyenSayisi
							});
						}
						else if (kalanGun == 0)
						{
							bildirimler.Add(new
							{
								DersId = ders.Id,
								DersAdi = ders.DersAdi,
								SinavTipi = "Vize",
								SinavTarihi = vizeSonTarih,
								KalanGun = 0,
								Mesaj = $"🚨 {ders.DersAdi} dersi için Vize sınav sonuçlarını açıklamak için son gününüz! ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)",
								Renk = "#ff0000",
								NotGirilmeyenSayisi = notGirilmeyenSayisi
							});
						}
						else
						{
							bildirimler.Add(new
							{
								DersId = ders.Id,
								DersAdi = ders.DersAdi,
								SinavTipi = "Vize",
								SinavTarihi = vizeSonTarih,
								KalanGun = kalanGun,
								Mesaj = $"🔴 {ders.DersAdi} dersi için Vize sınav sonuçlarını açıklama süresi geçti! ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)",
								Renk = "#cc0000",
								NotGirilmeyenSayisi = notGirilmeyenSayisi
							});
						}
					}
				}

				// Final sınavı kontrolü
				var finalTarihi = sinavTarihleri.FirstOrDefault(s => s.SinavTipi == "Final");
				if (finalTarihi != null)
				{
					var finalSonTarih = finalTarihi.Tarih.Date;
					var sonucAciklamaTarihi = finalSonTarih.AddDays(7);
					var kalanGun = (sonucAciklamaTarihi - sistemTarihi.Date).Days;

					// Bu ders için öğrenci kayıtlarını kontrol et - final notları girilmiş mi?
					// Tüm DersProgramiId'ler için kontrol et
					var tumOgrenciKayitlariFinal = await _context.OgrenciDersKayitlari
						.Where(k => dersProgramiIds.Contains(k.DersProgramiId) && 
						           k.AkademikYil == akademikYil && 
						           k.Donem == donem)
						.ToListAsync();

					// Öğrenci bazında gruplama yap - aynı öğrenci için birden fazla kayıt varsa, not girilmiş olanı öncelikli seç
					var ogrenciKayitlari = tumOgrenciKayitlariFinal
						.GroupBy(k => k.StudentId)
						.Select(g => g
							.OrderByDescending(k => k.FinalNot.HasValue) // Önce not girilmiş kayıtlar
							.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
							.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
							.First())
						.ToList();

					var notGirilmeyenSayisi = ogrenciKayitlari.Count(k => !k.FinalNot.HasValue);

					if (sistemTarihi.Date >= finalSonTarih && notGirilmeyenSayisi > 0)
					{
						if (kalanGun > 0)
						{
							bildirimler.Add(new
							{
								DersId = ders.Id,
								DersAdi = ders.DersAdi,
								SinavTipi = "Final",
								SinavTarihi = finalSonTarih,
								KalanGun = kalanGun,
								Mesaj = kalanGun == 1 
									? $"⚠️ {ders.DersAdi} dersi için Final sınav sonuçlarını açıklamak için son 1 gününüz kaldı! ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)"
									: $"⚠️ {ders.DersAdi} dersi için Final sınav sonuçlarını açıklamak için {kalanGun} gününüz kaldı. ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)",
								Renk = kalanGun <= 2 ? "#ff3366" : "#ff9900",
								NotGirilmeyenSayisi = notGirilmeyenSayisi
							});
						}
						else if (kalanGun == 0)
						{
							bildirimler.Add(new
							{
								DersId = ders.Id,
								DersAdi = ders.DersAdi,
								SinavTipi = "Final",
								SinavTarihi = finalSonTarih,
								KalanGun = 0,
								Mesaj = $"🚨 {ders.DersAdi} dersi için Final sınav sonuçlarını açıklamak için son gününüz! ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)",
								Renk = "#ff0000",
								NotGirilmeyenSayisi = notGirilmeyenSayisi
							});
						}
						else
						{
							bildirimler.Add(new
							{
								DersId = ders.Id,
								DersAdi = ders.DersAdi,
								SinavTipi = "Final",
								SinavTarihi = finalSonTarih,
								KalanGun = kalanGun,
								Mesaj = $"🔴 {ders.DersAdi} dersi için Final sınav sonuçlarını açıklama süresi geçti! ({notGirilmeyenSayisi} öğrencinin notu girilmemiş)",
								Renk = "#cc0000",
								NotGirilmeyenSayisi = notGirilmeyenSayisi
							});
						}
					}
				}
			}

			return bildirimler.OrderBy(b => ((dynamic)b).KalanGun).ToList();
		}

		// Öğretmenin email'ine göre hangi sınıfın öğretmeni olduğunu belirle
		private string GetOgretmenSinifi(string? email)
		{
			if (string.IsNullOrEmpty(email))
				return string.Empty;

			return email.ToLower() switch
			{
				"ogretmen@obs.local" => "1. Sınıf",
				"ogretmen2@obs.local" => "2. Sınıf",
				"ogretmen3@obs.local" => "3. Sınıf",
				"ogretmen4@obs.local" => "4. Sınıf",
				_ => string.Empty
			};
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
					"Yabancı Dil II", "Matematik II", "Fizik II", "Lineer Cebir",
					"Ayrık Matematik", "Nesneye Yönelik Programlama"
				},
				["2. Sınıf"] = new List<string>
				{
					"Matematik II", "Fizik II", "Veri Yapıları", "Nesne Yönelimli Programlama",
					"Algoritmalar", "Lineer Cebir", "Türk Dili II", "İngilizce II"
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

		public async Task<IActionResult> DersNotlari(int id)
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğretmenin kendi dersine erişip erişemediğini kontrol et
			// ÖNEMLİ: Öğretmen sadece kendisine atanan derslere erişebilir (OgretmenId kontrolü)
			var ders = await _context.DersProgramlari.FirstOrDefaultAsync(d => d.Id == id && d.OgretmenId == user.Id);
			if (ders == null)
			{
				TempData["Error"] = "Bu derse erişim yetkiniz bulunmamaktadır veya ders bulunamadı.";
				return RedirectToAction("Index");
			}

			// Dönem durumunu kontrol et - kapalı dönemde not girişi yapılamaz
			var aktifDonem = await _context.AktifDonemler
				.Where(a => a.Aktif)
				.OrderByDescending(a => a.OlusturmaTarihi)
				.FirstOrDefaultAsync();

			var donemKapali = false;
			if (aktifDonem != null && aktifDonem.Donem == ders.Donem && aktifDonem.Durum == "Closed")
			{
				donemKapali = true;
			}

			ViewBag.DonemKapali = donemKapali;
			ViewBag.AktifDonem = aktifDonem;

			// Aktif dönemdeki kayıtları getir (anlık güncel liste)
			// ÖNEMLİ: Ders adına göre tüm DersProgramiId'leri bul (Index action'ındaki mantıkla aynı)
			var (aktifYil, aktifDonemNumarasi) = await GetAktifDonemAsync();
			
			// Bu ders adına sahip tüm DersProgramiId'lerini bul (öğretmen ID'sine bakmadan)
			var dersProgramiIds = await _context.DersProgramlari
				.Where(dp => dp.DersAdi == ders.DersAdi && 
				            dp.Sinif == ders.Sinif && 
				            dp.Bolum == ders.Bolum)
				.Select(dp => dp.Id)
				.ToListAsync();
			
			// Eğer hiç ID bulunamazsa, en azından mevcut ID'yi kullan
			if (!dersProgramiIds.Any())
			{
				dersProgramiIds.Add(id);
			}
			
			// Bu derslere kayıtlı tüm öğrenci kayıtlarını getir
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => dersProgramiIds.Contains(k.DersProgramiId) && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonemNumarasi)
				.ToListAsync();

			// Öğrenci bazında gruplama yap - her öğrenci için tek bir kayıt seç
			// Öncelik: 1) Öğretmenin kendi DersProgramiId'sine ait kayıt, 2) En son kayıt tarihi, 3) En yüksek ID
			var kayitlar = tumKayitlar
				.GroupBy(k => k.StudentId)
				.Select(g => g
					.OrderByDescending(k => k.DersProgramiId == id) // Önce öğretmenin kendi dersine ait kayıt
					.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
					.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
					.First())
				.ToList();

			var ogrenciIds = kayitlar.Select(k => k.StudentId).Distinct().ToList();
			var ogrenciler = await _context.Users
				.Where(u => ogrenciIds.Contains(u.Id))
				.ToDictionaryAsync(u => u.Id, u => u);

			var model = new OgretmenDersNotViewModel
			{
				Ders = ders,
				Kayitlar = kayitlar.Select(k => new OgrenciNotItem
				{
					KayitId = k.Id,
					StudentId = k.StudentId,
					StudentEmail = ogrenciler.ContainsKey(k.StudentId) ? ogrenciler[k.StudentId].Email ?? "Bilinmiyor" : "Bilinmiyor",
					StudentAdSoyad = ogrenciler.ContainsKey(k.StudentId) 
						? (!string.IsNullOrWhiteSpace(ogrenciler[k.StudentId].Ad) || !string.IsNullOrWhiteSpace(ogrenciler[k.StudentId].Soyad))
							? $"{ogrenciler[k.StudentId].Ad ?? ""} {ogrenciler[k.StudentId].Soyad ?? ""}".Trim()
							: (ogrenciler[k.StudentId].UserName ?? ogrenciler[k.StudentId].Email)
						: null,
					VizeNot = k.VizeNot,
					FinalNot = k.FinalNot,
					ButNot = k.ButNot, // Bütünleme notu
					HamNot = k.HamNot,
					HarfNotu = k.HarfNotu
				}).OrderByDescending(x => x.ButNot ?? x.FinalNot ?? x.HamNot ?? 0).ToList()
			};

			if (TempData["Success"] != null)
			{
				ViewBag.SuccessMessage = TempData["Success"];
			}
			if (TempData["Error"] != null)
			{
				ViewBag.ErrorMessage = TempData["Error"];
			}

			return View(model);
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersNotlari(int dersProgramiId, List<OgrenciNotInput> ogrenciler)
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğretmenin kendi dersine erişip erişemediğini kontrol et
			// ÖNEMLİ: Öğretmen sadece kendisine atanan derslere erişebilir (OgretmenId kontrolü)
			var ders = await _context.DersProgramlari.FirstOrDefaultAsync(d => d.Id == dersProgramiId && d.OgretmenId == user.Id);
			if (ders == null)
			{
				TempData["Error"] = "Bu derse erişim yetkiniz bulunmamaktadır veya ders bulunamadı.";
				return RedirectToAction("Index");
			}

			// Dönem durumunu kontrol et - kapalı dönemde not girişi yapılamaz
			// Aktif dönemi al ve dersin dönemi ile eşleşip eşleşmediğini kontrol et
			var aktifDonem = await _context.AktifDonemler
				.Where(a => a.Aktif)
				.OrderByDescending(a => a.OlusturmaTarihi)
				.FirstOrDefaultAsync();

			// Aktif dönem varsa ve dersin dönemi ile eşleşiyorsa kontrol et
			if (aktifDonem != null && aktifDonem.Donem == ders.Donem)
			{
				if (aktifDonem.Durum == "Closed")
				{
					TempData["Error"] = "Bu dönem kapatılmıştır. Not girişi yapılamaz. Yeni dönem başlatıldığında not girişleri tekrar açılacaktır.";
					return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
				}
			}

			if (ogrenciler == null || ogrenciler.Count == 0)
			{
				TempData["Error"] = "Güncellenecek öğrenci kaydı bulunamadı.";
				return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
			}

			// Bu ders adına sahip tüm DersProgramiId'lerini bul (öğretmen ID'sine bakmadan)
			var dersProgramiIds = await _context.DersProgramlari
				.Where(dp => dp.DersAdi == ders.DersAdi && 
				            dp.Sinif == ders.Sinif && 
				            dp.Bolum == ders.Bolum)
				.Select(dp => dp.Id)
				.ToListAsync();
			
			// Eğer hiç ID bulunamazsa, en azından mevcut ID'yi kullan
			if (!dersProgramiIds.Any())
			{
				dersProgramiIds.Add(dersProgramiId);
			}
			
			var kayitIds = ogrenciler.Select(o => o.KayitId).ToList();
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => kayitIds.Contains(k.Id) && dersProgramiIds.Contains(k.DersProgramiId))
				.ToListAsync();

			// Aynı öğrenci için birden fazla kayıt varsa, sadece öğretmenin kendi DersProgramiId'sine ait kaydı güncelle
			var kayitlar = tumKayitlar
				.GroupBy(k => k.StudentId)
				.Select(g => g
					.OrderByDescending(k => k.DersProgramiId == dersProgramiId) // Önce öğretmenin kendi dersine ait kayıt
					.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
					.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
					.First())
				.ToList();

			// Öğrenci sayısını kontrol et (< 10 öğrenci durumunda manuel harf notu girişi yapılabilir)
			int ogrenciSayisi = kayitlar.Count;
			bool manuelHarfNotuGirisi = ogrenciSayisi < 10;

			
			foreach (var kayit in kayitlar)
			{
				var input = ogrenciler.FirstOrDefault(o => o.KayitId == kayit.Id);
				if (input == null)
				{
					continue;
				}
				var oncekiVizeNot = kayit.VizeNot;
				var oncekiFinalNot = kayit.FinalNot;
				var oncekiButNot = kayit.ButNot;
				var oncekiHamNot = kayit.HamNot;
				
				kayit.VizeNot = input.VizeNot;
				kayit.FinalNot = input.FinalNot;
				kayit.ButNot = input.ButNot; // Bütünleme notu
				
				// Ham notu hesapla: Vize %40 + Final %60 (ButNot varsa FinalNot yerine ButNot kullanılır)
				// ÖNEMLİ: ButNot varsa, FinalNot yok sayılır ve ButNot kullanılır
				var finalNotuKullanilacak = input.ButNot.HasValue ? input.ButNot.Value : input.FinalNot;
				
				if (input.VizeNot.HasValue && finalNotuKullanilacak.HasValue)
				{
					kayit.HamNot = (int)Math.Round(input.VizeNot.Value * 0.4 + finalNotuKullanilacak.Value * 0.6);
				}
				else if (finalNotuKullanilacak.HasValue)
				{
					// Sadece final/büt girildiyse, ham not = final/büt (geçici)
					kayit.HamNot = finalNotuKullanilacak.Value;
				}
				else
				{
					kayit.HamNot = input.VizeNot;
				}
				
				// ÖNEMLİ: Eğer ButNot girilmişse, KESINLIKLE temizleme!
				// ButNot kullanıldığında ham not ButNot ile hesaplanır, FinalNot ile değil
				// Sadece ButNot girilmemişse VE ham not >= 50 VE final not >= 50 ise temizle
				if (input.ButNot.HasValue)
				{
					// ButNot girilmişse, kullanılmalı (KESINLIKLE temizleme!)
					// ButNot'u kaydet (zaten yukarıda kaydedildi, ama emin olmak için)
					kayit.ButNot = input.ButNot;
				}
				// ÖNEMLİ: ButNot girilmemişse VE ham not >= 50 VE final not >= 50 ise, büte gerek yok
				// ANCAK: Eğer ButNot zaten veritabanında varsa (oncekiButNot), korunmalı
				// Sadece öğretmen ButNot'u açıkça silmişse (input.ButNot null VE oncekiButNot yoksa) temizle
				// Eğer oncekiButNot varsa, öğretmen sadece harf notunu değiştiriyor olabilir, ButNot korunmalı
				else if (!input.ButNot.HasValue && !oncekiButNot.HasValue && kayit.HamNot.HasValue && kayit.HamNot.Value >= AlLimit && 
				         kayit.FinalNot.HasValue && kayit.FinalNot.Value >= AlLimit)
				{
					// ButNot hiç girilmemiş VE ham not >= 50 VE final not >= 50 ise, büte gerek yok
					// Bu durumda büt notunu temizle (öğretmen hiç ButNot girmemiş)
					kayit.ButNot = null;
				}
				// Eğer oncekiButNot varsa ama input.ButNot null ise, ButNot'u koru
				// Çünkü öğretmen sadece harf notunu değiştiriyor olabilir
				
				// ÖNEMLİ: Harf notu kontrolü HER ZAMAN yapılmalı
				// Çünkü ham not >= 50 ise öğrenci geçmeli, FF olmamalı
				// Ham not değiştiyse veya ButNot güncellendiyse, harf notunu yeniden hesapla
				var hamNotDegisti = oncekiHamNot != kayit.HamNot;
				// ButNot güncellendi mi kontrol et: Önceki değer ile yeni değer farklı mı?
				var butNotGuncellendi = (oncekiButNot != input.ButNot) || (!oncekiButNot.HasValue && input.ButNot.HasValue) || (oncekiButNot.HasValue && !input.ButNot.HasValue);
				
				// ÖNEMLİ: Ham not >= 50 ise ve harf notu FF ise, harf notu kontrolü YAPILMALI
				// Ham not değişmese bile, mevcut harf notu FF ise ve ham not >= 50 ise, FF'den kurtarılmalı
				var harfNotuKontrolGerekli = (hamNotDegisti || butNotGuncellendi) || 
				                              (kayit.HamNot.HasValue && kayit.HamNot.Value >= AlLimit && kayit.HarfNotu == "FF");
				
				if (harfNotuKontrolGerekli)
				{
					// Ham not değiştiyse veya ButNot güncellendiyse, harf notunu yeniden hesapla
					// ÖNEMLİ: Bu kontrol manuel harf notu girişinden ÖNCE yapılmalı
					// Çünkü ham not değiştiğinde harf notu da değişebilir
					if (kayit.HamNot.HasValue)
					{
						// AL kuralı kontrolü: Ham not < AL veya Final/Büt not < AL ise FF
						bool alKuraliGecerli = false;
						if (kayit.HamNot.Value < AlLimit)
						{
							alKuraliGecerli = true;
						}
						else if (kayit.ButNot.HasValue)
						{
							if (kayit.ButNot.Value < AlLimit)
							{
								alKuraliGecerli = true;
							}
						}
						else if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
						{
							alKuraliGecerli = true;
						}
						
						if (alKuraliGecerli)
						{
							// AL kuralı geçerli: Mutlaka FF
							kayit.HarfNotu = "FF";
						}
						else
						{
							// AL kuralı geçerli değil: Ham not >= 50 ve Final/Büt not >= 50
							// ÖNEMLİ: Eğer mevcut harf notu FF ise ve AL kuralı geçerli değilse, harf notunu güncelle
							// Çünkü öğrenci artık geçmiş durumda
							if (kayit.HarfNotu == "FF")
							{
								// < 10 öğrenci durumunda: Harf notu manuel girilebilir
								// AL kuralı geçerli değilse, FF'den kurtar
								// Öğretmen manuel harf notu girecek, bu yüzden null yap
								if (manuelHarfNotuGirisi)
								{
									// < 10 öğrenci: Harf notunu null yap, öğretmen manuel girecek
									// Ama FF'den kurtar, çünkü AL kuralı geçerli değil
									kayit.HarfNotu = null; // Null, öğretmen manuel girecek
								}
								// ≥ 10 öğrenci: Harf notu "Çan Hesapla" butonuna basıldığında hesaplanacak
								// Bu yüzden burada değiştirmiyoruz, FF kalabilir (çünkü "Çan Hesapla" yapılacak)
							}
							
							// ÖNEMLİ: ButNot girilmişse korunmalı, harf notu ne olursa olsun
							// ButNot sadece öğretmen tarafından manuel olarak silinmişse (input.ButNot null ise) temizlenir
						}
					}
				}

				// ÖNEMLİ: Manuel harf notu girişi kontrolü, ham not değişikliği kontrolünden SONRA yapılmalı
				// Çünkü ham not değiştiğinde harf notu da değişebilir
				// < 10 öğrenci durumunda: Manuel harf notu girişi yapılabilir
				// ANCAK: AL (Alt Limit) kuralı geçerlidir - Resmî Kural
				// Öğrenci sayısı 10'un altında olsa bile AL kuralı geçerlidir
				// Final (ya da ham başarı notu) AL'nin altındaysa öğrenci FF alır
				if (manuelHarfNotuGirisi && !string.IsNullOrWhiteSpace(input.HarfNotu))
				{
					// Manuel girilen harf notunu kaydet (büyük harfe çevir)
					var harfNotu = input.HarfNotu.Trim().ToUpper();
					
					// Geçerli harf notları kontrolü
					var gecerliHarfNotlari = new[] { "AA", "BA", "BB", "CB", "CC", "DC", "DD", "FF" };
					if (gecerliHarfNotlari.Contains(harfNotu))
					{
						// 4. EVRENSEL KURAL (AL – ALT LİMİT) - Resmî Kural
						// Final (ya da ham başarı notu) AL'nin altındaysa öğrenci FF alır
						// Ham not < AL veya Final not < AL ise: HARF_NOTU = FF (manuel giriş olsa bile)
						bool alKuraliGecerli = false;
						
						// Ham not kontrolü
						if (kayit.HamNot.HasValue && kayit.HamNot.Value < AlLimit)
						{
							alKuraliGecerli = true;
						}
						// Final/Büt not kontrolü (ham not yoksa veya ek kontrol olarak)
						// ÖNEMLİ: ButNot varsa FinalNot yerine ButNot kontrol edilir
						else if (kayit.ButNot.HasValue)
						{
							if (kayit.ButNot.Value < AlLimit)
							{
								alKuraliGecerli = true;
							}
						}
						else if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
						{
							alKuraliGecerli = true;
						}
						
						if (alKuraliGecerli)
						{
							// AL kuralı geçerli: Mutlaka FF
							kayit.HarfNotu = "FF";
						}
						else
						{
							// AL kuralı geçerli değil: Öğretmenin seçtiği harf notu
							// ANCAK: AL kuralı geçerli değilse FF seçilemez
							if (harfNotu == "FF")
							{
								// AL kuralı geçerli değilse FF seçilemez, null yap (öğretmen tekrar seçsin)
								kayit.HarfNotu = null;
							}
							else
							{
								kayit.HarfNotu = harfNotu;
							}
							
							// ÖNEMLİ: ButNot girilmişse korunmalı, harf notu ne olursa olsun
							// ButNot sadece öğretmen tarafından manuel olarak silinmişse (input.ButNot null ise) temizlenir
							// Aksi halde, öğretmen ButNot girmişse korunmalı
						}
					}
					else
					{
					// Geçersiz harf notu girilmişse, AL kuralına göre FF veya boş bırak
					bool alKuraliGecerli = false;
					if (kayit.HamNot.HasValue && kayit.HamNot.Value < AlLimit)
					{
						alKuraliGecerli = true;
					}
					// ÖNEMLİ: ButNot varsa FinalNot yerine ButNot kontrol edilir
					else if (kayit.ButNot.HasValue)
					{
						if (kayit.ButNot.Value < AlLimit)
						{
							alKuraliGecerli = true;
						}
					}
					else if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
					{
						alKuraliGecerli = true;
					}
						
						if (alKuraliGecerli)
						{
							kayit.HarfNotu = "FF";
						}
						// Aksi halde geçersiz girişi yok say (mevcut değer korunur)
					}
				}
				else if (manuelHarfNotuGirisi && kayit.HamNot.HasValue && string.IsNullOrWhiteSpace(input.HarfNotu))
				{
					// Manuel giriş yapılmamış ama ham not varsa, AL kuralını uygula
					// Ham not < AL veya Final/Büt not < AL ise: FF
					// ÖNEMLİ: Eğer harf notu zaten null yapılmışsa (önceki adımda FF'den kurtarıldıysa), 
					// AL kuralı geçerli değilse harf notunu null bırak (öğretmen manuel girecek)
					bool alKuraliGecerli = false;
					if (kayit.HamNot.Value < AlLimit)
					{
						alKuraliGecerli = true;
					}
					// ÖNEMLİ: ButNot varsa FinalNot yerine ButNot kontrol edilir
					else if (kayit.ButNot.HasValue)
					{
						if (kayit.ButNot.Value < AlLimit)
						{
							alKuraliGecerli = true;
						}
					}
					else if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
					{
						alKuraliGecerli = true;
					}
					
					if (alKuraliGecerli)
					{
						// AL kuralı geçerli: Mutlaka FF
						kayit.HarfNotu = "FF";
					}
					else
					{
						// AL kuralı geçerli değil: Ham not >= 50 ve Final/Büt not >= 50
						// Eğer harf notu boşsa veya FF ise, null yap (öğretmen manuel girecek)
						// Çünkü < 10 öğrenci durumunda öğretmen manuel harf notu girmeli
						if (string.IsNullOrEmpty(kayit.HarfNotu) || kayit.HarfNotu == "FF")
						{
							// Harf notunu null yap, öğretmen manuel girecek
							kayit.HarfNotu = null;
						}
						
						// ÖNEMLİ: ButNot girilmişse korunmalı, harf notu ne olursa olsun
						// ButNot sadece öğretmen tarafından manuel olarak silinmişse (input.ButNot null ise) temizlenir
					}
				}
				// ≥ 10 öğrenci durumunda: Harf notları sadece "Çan Hesapla" butonuyla atanacak
			}

			await _context.SaveChangesAsync();

			// DEBUG: SaveChangesAsync() sonrası değerleri kontrol et
			foreach (var kayit in kayitlar)
			{
				var input = ogrenciler.First(o => o.KayitId == kayit.Id);
				// Veritabanından tekrar oku (detached entity olabilir)
				var kayitDb = await _context.OgrenciDersKayitlari.FindAsync(kayit.Id);
			}


			// Notlar kaydedildi - harf notları otomatik hesaplanmıyor
			// Harf notları sadece "Çan Hesapla" butonuna tıklandığında hesaplanacak
			TempData["Success"] = "Notlar kaydedildi.";

			return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> HesaplaBagil(int dersProgramiId)
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğretmenin kendi dersine erişip erişemediğini kontrol et
			// ÖNEMLİ: Öğretmen sadece kendisine atanan derslere erişebilir (OgretmenId kontrolü)
			var ders = await _context.DersProgramlari.FirstOrDefaultAsync(d => d.Id == dersProgramiId && d.OgretmenId == user.Id);
			if (ders == null)
			{
				TempData["Error"] = "Bu derse erişim yetkiniz bulunmamaktadır veya ders bulunamadı.";
				return RedirectToAction("Index");
			}

			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonemNumarasi) = await GetAktifDonemAsync();

			// Bu ders adına sahip tüm DersProgramiId'lerini bul (öğretmen ID'sine bakmadan)
			var dersProgramiIds = await _context.DersProgramlari
				.Where(dp => dp.DersAdi == ders.DersAdi && 
				            dp.Sinif == ders.Sinif && 
				            dp.Bolum == ders.Bolum)
				.Select(dp => dp.Id)
				.ToListAsync();
			
			// Eğer hiç ID bulunamazsa, en azından mevcut ID'yi kullan
			if (!dersProgramiIds.Any())
			{
				dersProgramiIds.Add(dersProgramiId);
			}

			// Tüm ders kayıtlarını al (aynı ders adına sahip tüm kayıtlar)
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => dersProgramiIds.Contains(k.DersProgramiId) && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonemNumarasi &&
				           k.VizeNot.HasValue && k.FinalNot.HasValue)
				.ToListAsync();

			if (!tumKayitlar.Any())
			{
				TempData["Error"] = "Bağıl değerlendirme için önce vize ve final notlarını giriniz.";
				return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
			}

			// Öğrenci bazında gruplama - her öğrenci için tek bir kayıt (not girilmiş olanı öncelikli)
			var kayitlar = tumKayitlar
				.GroupBy(k => k.StudentId)
				.Select(g => g
					.OrderByDescending(k => k.VizeNot.HasValue && k.FinalNot.HasValue) // Önce hem vize hem final girilmiş olanlar
					.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
					.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
					.First())
				.ToList();

			// 3. Yöntem Seçimi (Öğrenci Sayısına Göre)
			// EĞER öğrenci_sayısı < 10: OTOMATİK HESAPLAMA YAPMA
			int ogrenciSayisi = kayitlar.Count;
			if (ogrenciSayisi < 10)
			{
				TempData["Error"] = "Bağıl değerlendirme için en az 10 öğrenci gereklidir. Bu ders için öğrenci sayısı yetersiz olduğundan harf notları manuel olarak girilmelidir.";
				return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
			}

			await ApplyBagilDegerlendirme(kayitlar);

			await _context.SaveChangesAsync();

			// Harf notları girildikten sonra, etkilenen öğrencilerin AGNO'larını güncelle
			var etkilenenOgrenciIds = kayitlar.Select(k => k.StudentId).Distinct().ToList();
			await GuncelleOgrenciAGNOLariAsync(etkilenenOgrenciIds);

			TempData["Success"] = "Bağıl değerlendirme tamamlandı ve harf notları güncellendi.";
			return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
		}

		private async Task ApplyBagilDegerlendirme(List<OgrenciDersKaydi> kayitlar)
		{
			int count = kayitlar.Count;
			
			// 1. Ham Başarı Notu Hesabı
			// Ham Not = Vize %40 + Final %60 (ButNot varsa FinalNot yerine ButNot kullanılır)
			foreach (var kayit in kayitlar)
			{
				// ÖNEMLİ: ButNot varsa FinalNot yerine ButNot kullanılır
				var finalNotuKullanilacak = kayit.ButNot.HasValue ? kayit.ButNot.Value : kayit.FinalNot;
				
				if (kayit.VizeNot.HasValue && finalNotuKullanilacak.HasValue)
				{
					kayit.HamNot = (int)Math.Round(kayit.VizeNot.Value * 0.4 + finalNotuKullanilacak.Value * 0.6);
				}
			}

			var hamNotlar = kayitlar.Where(k => k.HamNot.HasValue).Select(k => k.HamNot!.Value).ToList();
			
			if (!hamNotlar.Any())
			{
				await Task.CompletedTask;
				return;
			}

			var mean = hamNotlar.Average();

			// 3. Yöntem Seçimi (Öğrenci Sayısına Göre)
			// EĞER öğrenci_sayısı >= 30: T-SKORU YÖNTEMİ
			// EĞER 10 <= öğrenci_sayısı < 30: YÜZDELİK DAĞILIM YÖNTEMİ
			// EĞER öğrenci_sayısı < 10: OTOMATİK HESAPLAMA YAPMA

			if (count >= 30)
			{
				// 5. T-Skoru Yöntemi (Öğrenci Sayısı ≥ 30)
				var stdDev = CalculateStdDev(hamNotlar, mean);
				var band = GetTable1Band(mean);
				
				foreach (var kayit in kayitlar)
				{
					if (!kayit.HamNot.HasValue)
					{
						continue;
					}

					// 4. EVRENSEL KURAL (AL – ALT LİMİT)
					// EĞER ham_not < AL: HARF_NOTU = FF (DİĞER TÜM HESAPLAMALARI ATLA)
					if (kayit.HamNot.Value < AlLimit)
					{
						kayit.HarfNotu = "FF";
						continue;
					}

					// 5.2 T-Skoru Hesabı: T = 10 * ((X - X̄) / σ) + 50
					var tScore = stdDev == 0 ? 50 : ((kayit.HamNot.Value - mean) / stdDev) * 10 + 50;
					
					// 5.4 T-Skoruna Göre Harfli Not (Tablo 1)
					kayit.HarfNotu = GetLetterFromTScore(band, tScore);
					
					// ÖNEMLİ: Eğer harf notu FF değilse, büt notunu temizle
					if (kayit.HarfNotu != "FF" && kayit.ButNot.HasValue)
					{
						kayit.ButNot = null;
					}
				}
			}
			else if (count >= 10)
			{
				// 6. Yüzdelik Dağılım Yöntemi (10 ≤ Öğrenci < 30)
				// 6.1 Sıralama: Öğrencileri ham nota göre azalan sırala
				// 6.2 Sınıf Ortalamasına Göre Tablo Seç
				var band = GetTable2Band(mean);
				
				// 6.3 Yüzdelik Dağıtım
				AssignByPercentagesHamNot(kayitlar, band, hamNotlar);
			}
			else
			{
				// 7. Öğrenci Sayısı < 10
				// Hiçbir istatistiksel hesaplama yapma
				// Harf notu öğretim elemanı tarafından manuel girilir
				// Sistem otomatik not üretmez
				// Bu durumda harf notu atanmaz (boş bırakılır veya mevcut değer korunur)
				// Ancak AL kuralı yine de uygulanmalı
				foreach (var kayit in kayitlar)
				{
					if (kayit.HamNot.HasValue)
					{
						// 4. EVRENSEL KURAL (AL – ALT LİMİT)
						// EĞER ham_not < AL: HARF_NOTU = FF
						if (kayit.HamNot.Value < AlLimit)
						{
							kayit.HarfNotu = "FF";
						}
						// Aksi halde harf notu atanmaz (manuel girilmesi gerekir)
						
						// ÖNEMLİ: Eğer harf notu FF değilse, büt notunu temizle
						if (!string.IsNullOrEmpty(kayit.HarfNotu) && kayit.HarfNotu != "FF" && kayit.ButNot.HasValue)
						{
							kayit.ButNot = null;
						}
					}
				}
			}
			await Task.CompletedTask;
		}

		private static double CalculateStdDev(List<int> values, double mean)
		{
			if (!values.Any())
			{
				return 0;
			}
			var variance = values.Sum(v => Math.Pow(v - mean, 2)) / values.Count;
			return Math.Sqrt(variance);
		}

		private static BagilTableTBand GetTable1Band(double ort)
		{
			return BagilTable1.FirstOrDefault(b => ort >= b.MinOrt && ort <= b.MaxOrt)
				?? BagilTable1.Last();
		}

		private static BagilTablePercentBand GetTable2Band(double ort)
		{
			return BagilTable2.FirstOrDefault(b => ort >= b.MinOrt && ort <= b.MaxOrt)
				?? BagilTable2.Last();
		}

		private static string GetLetterFromTScore(BagilTableTBand band, double tScore)
		{
			foreach (var pair in band.Thresholds.OrderByDescending(x => x.Value))
			{
				if (tScore >= pair.Value)
				{
					return pair.Key;
				}
			}
			return "FF";
		}

		private static void AssignByPercentages(List<OgrenciDersKaydi> kayitlar, BagilTablePercentBand band)
		{
			var ordered = kayitlar.OrderByDescending(k => k.HamNot).ToList();
			var quotasRaw = band.Percentages.Select(p => p / 100.0 * ordered.Count).ToList();
			var counts = quotasRaw.Select(q => (int)Math.Floor(q)).ToArray();
			int remainder = ordered.Count - counts.Sum();

			var fractional = quotasRaw.Select((q, index) => new { Index = index, Fraction = q - Math.Floor(q) })
				.OrderByDescending(x => x.Fraction)
				.ToList();

			int f = 0;
			while (remainder > 0 && f < fractional.Count)
			{
				counts[fractional[f].Index]++;
				remainder--;
				f++;
			}

			var letters = band.Letters;
			int pos = 0;
			for (int i = 0; i < letters.Length; i++)
			{
				for (int j = 0; j < counts[i] && pos < ordered.Count; j++, pos++)
				{
					var kayit = ordered[pos];
					kayit.HarfNotu = kayit.HamNot < AlLimit ? "FF" : letters[i];
				}
			}

			while (pos < ordered.Count)
			{
				var kayit = ordered[pos++];
				kayit.HarfNotu = kayit.HamNot < AlLimit ? "FF" : "FF";
			}
		}

		private static void AssignByPercentagesHamNot(List<OgrenciDersKaydi> kayitlar, BagilTablePercentBand band, List<int> hamNotlar)
		{
			// 6.1 Sıralama: Öğrencileri ham nota göre azalan sırala
			var ordered = kayitlar.Where(k => k.HamNot.HasValue)
				.OrderByDescending(k => k.HamNot!.Value)
				.ToList();
			
			// 6.3 Yüzdelik Dağıtım: Öğrenci sırasına göre yüzdelik dilimleri hesapla
			var quotasRaw = band.Percentages.Select(p => p / 100.0 * ordered.Count).ToList();
			var counts = quotasRaw.Select(q => (int)Math.Floor(q)).ToArray();
			int remainder = ordered.Count - counts.Sum();

			// Kalan öğrencileri dağıt (en yüksek kesirli kısımdan başlayarak)
			var fractional = quotasRaw.Select((q, index) => new { Index = index, Fraction = q - Math.Floor(q) })
				.OrderByDescending(x => x.Fraction)
				.ToList();

			int f = 0;
			while (remainder > 0 && f < fractional.Count)
			{
				counts[fractional[f].Index]++;
				remainder--;
				f++;
			}

			// Sabit yüzdelik oranlara göre harf notu ata
			var letters = band.Letters;
			int pos = 0;
			for (int i = 0; i < letters.Length; i++)
			{
				for (int j = 0; j < counts[i] && pos < ordered.Count; j++, pos++)
				{
					var kayit = ordered[pos];
					
					// 4. EVRENSEL KURAL (AL – ALT LİMİT)
					// EĞER ham_not < AL: HARF_NOTU = FF (DİĞER TÜM HESAPLAMALARI ATLA)
					if (kayit.HamNot!.Value < AlLimit)
					{
						kayit.HarfNotu = "FF";
					}
					else
					{
						// Yüzdelik dağılıma göre harf notu ata
						kayit.HarfNotu = letters[i];
						
						// ÖNEMLİ: Eğer harf notu FF değilse, büt notunu temizle
						if (kayit.HarfNotu != "FF" && kayit.ButNot.HasValue)
						{
							kayit.ButNot = null;
						}
					}
				}
			}

			// Kalan öğrenciler için (eğer varsa)
			while (pos < ordered.Count)
			{
				var kayit = ordered[pos++];
				
				// 4. EVRENSEL KURAL (AL – ALT LİMİT)
				if (kayit.HamNot!.Value < AlLimit)
				{
					kayit.HarfNotu = "FF";
				}
				else
				{
					// En düşük not: FF
					kayit.HarfNotu = "FF";
				}
				
				// ÖNEMLİ: Eğer harf notu FF değilse, büt notunu temizle
				if (kayit.HarfNotu != "FF" && kayit.ButNot.HasValue)
				{
					kayit.ButNot = null;
				}
			}
		}

		private static readonly List<BagilTableTBand> BagilTable1 = new List<BagilTableTBand>
		{
			new BagilTableTBand(80,100,new Dictionary<string,int>{{"AA",57},{"BA",52},{"BB",47},{"CB",42},{"CC",37},{"DC",32},{"DD",27}}),
			new BagilTableTBand(70,79.99,new Dictionary<string,int>{{"AA",59},{"BA",54},{"BB",49},{"CB",44},{"CC",39},{"DC",34},{"DD",29}}),
			new BagilTableTBand(62.5,69.99,new Dictionary<string,int>{{"AA",61},{"BA",56},{"BB",51},{"CB",46},{"CC",41},{"DC",36},{"DD",31}}),
			new BagilTableTBand(57.5,62.49,new Dictionary<string,int>{{"AA",63},{"BA",58},{"BB",53},{"CB",48},{"CC",43},{"DC",38},{"DD",33}}),
			new BagilTableTBand(52.5,57.49,new Dictionary<string,int>{{"AA",65},{"BA",60},{"BB",55},{"CB",50},{"CC",45},{"DC",40},{"DD",35}}),
			new BagilTableTBand(47.5,52.49,new Dictionary<string,int>{{"AA",67},{"BA",62},{"BB",57},{"CB",52},{"CC",47},{"DC",42},{"DD",37}}),
			new BagilTableTBand(42.5,47.49,new Dictionary<string,int>{{"AA",69},{"BA",64},{"BB",59},{"CB",54},{"CC",49},{"DC",44},{"DD",40}}),
			new BagilTableTBand(0,42.49,new Dictionary<string,int>{{"AA",71},{"BA",66},{"BB",61},{"CB",56},{"CC",51},{"DC",47},{"DD",43}})
		};

		private static readonly List<BagilTablePercentBand> BagilTable2 = new List<BagilTablePercentBand>
		{
			new BagilTablePercentBand(70,100, new []{"AA","BA","BB","CB","CC","DC","DD","FF"}, new []{24.0,15.2,22.8,11.6,17.4,4.8,3.2,1}),
			new BagilTablePercentBand(62.5,69.99, new []{"AA","BA","BB","CB","CC","DC","DD","FF"}, new []{18.0,14.4,21.6,12.8,19.2,7.2,4.8,2}),
			new BagilTablePercentBand(57.5,62.49, new []{"AA","BA","BB","CB","CC","DC","DD","FF"}, new []{14.0,12.8,19.2,14.4,21.6,9,6,3}),
			new BagilTablePercentBand(52.5,57.49, new []{"AA","BA","BB","CB","CC","DC","DD","FF"}, new []{10.0,11.6,17.4,14.8,22.2,12,8,4}),
			new BagilTablePercentBand(47.5,52.49, new []{"AA","BA","BB","CB","CC","DC","DD","FF"}, new []{7.0,9.6,14.4,15.2,22.8,14.4,9.6,7}),
			new BagilTablePercentBand(42.5,47.49, new []{"AA","BA","BB","CB","CC","DC","DD","FF"}, new []{4.0,8,12,14.8,22.2,17.4,11.6,10}),
			new BagilTablePercentBand(0,42.49, new []{"AA","BA","BB","CB","CC","DC","DD","FF"}, new []{3.0,6,9,14.4,21.6,19.2,12.8,14})
		};

		private record BagilTableTBand(double MinOrt, double MaxOrt, Dictionary<string, int> Thresholds);
		private record BagilTablePercentBand(double MinOrt, double MaxOrt, string[] Letters, double[] Percentages);

		// Aktif dönemi getiren helper method (sistem tarihine göre)
		protected async Task<(int AkademikYil, int Donem)> GetAktifDonemAsync()
		{
			return await _sistemTarihiService.GetAktifDonemAsync();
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
					["Lineer Cebir"] = 5,
					["Ayrık Matematik"] = 5,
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
					["Bilgisayar Organizasyonu ve Tasarım"] = 5,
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

		// Sınıf string'ini sayıya çeviren helper method
		private int ParseSinif(string sinif)
		{
			if (string.IsNullOrEmpty(sinif))
				return 0;

			// "1. Sınıf" -> 1, "2. Sınıf" -> 2, vb.
			var match = System.Text.RegularExpressions.Regex.Match(sinif, @"(\d+)");
			if (match.Success && int.TryParse(match.Groups[1].Value, out var numara))
			{
				return numara;
			}

			return 0;
		}

		// Ders adına göre dönem belirleme metodu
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
			if (sinifNumarasi == 2 && guzDersleri2Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase)))
				return 1; // Güz

			// 2. Sınıf Bahar dersleri (4. Yarıyıl)
			var baharDersleri2Sinif = new[] { "Olasılık ve İstatistik", "Bilgisayar Organizasyonu ve Tasarımı", "Bilgisayar Organizasyonu ve Tasarım", "Otomata Teorisi", "Web Programlama", "Elektronik Devreler", "Sinyaller ve Sistemler" };
			if (sinifNumarasi == 2 && baharDersleri2Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase)))
				return 2; // Bahar

			// 3. sınıf Güz dersleri (5. Yarıyıl)
			var guzDersleri3Sinif = new[] { "İşletim Sistemleri", "Yazılım Mühendisliği", "Mikrodenetleyiciler", "Veri Tabanı Yönetim Sistemleri", "Seçmeli Ders I", "Seçmeli Ders II", "Üniversite Seçmeli Ders I", "Seçmeli Ders 1", "Seçmeli Ders 2", "Üniversite Seçmeli Ders 1" };
			if (sinifNumarasi == 3 && guzDersleri3Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.Contains(d, StringComparison.OrdinalIgnoreCase)))
				return 1; // Güz

			// 3. sınıf Bahar dersleri (6. Yarıyıl)
			var baharDersleri3Sinif = new[] { "Algoritmaların Tasarımı ve Analizi", "Bilgisayar Ağları", "Paralel Programlamaya Giriş", "Kontrol Sistemleri", "Seçmeli Ders III", "Seçmeli Ders IV", "Üniversite Seçmeli Ders II", "Seçmeli Ders 3", "Seçmeli Ders 4", "Üniversite Seçmeli Ders 2" };
			if (sinifNumarasi == 3 && baharDersleri3Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.Contains(d, StringComparison.OrdinalIgnoreCase)))
				return 2; // Bahar

			// 4. sınıf Güz dersleri (7. Yarıyıl)
			var guzDersleri4Sinif = new[] { "İş Sağlığı ve Güvenliği I", "İş Sağlığı ve Güvenliği", "Seçmeli Tasarım I", "Mobil Programlama", "Bilgisayar Grafiği", "Mühendislik Ekonomisine Giriş", "Seçmeli Ders V", "Seçmeli Ders VI", "Üniversite Seçmeli Ders III", "Seçmeli Ders 5", "Seçmeli Ders 6", "Üniversite Seçmeli Ders 3" };
			if (sinifNumarasi == 4 && guzDersleri4Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.Contains(d, StringComparison.OrdinalIgnoreCase)))
				return 1; // Güz

			// 4. sınıf Bahar dersleri (8. Yarıyıl)
			var baharDersleri4Sinif = new[] { "Seçmeli Tasarım II", "Staj", "Bilgisayar Müh. Lab", "Bilgisayar Müh. Uygulamaları", "Seçmeli Ders VII", "Fakülte Teknik Seçmeli Ders", "Üniversite Seçmeli Ders IV", "Seçmeli Ders 7", "Üniversite Seçmeli Ders 4" };
			if (sinifNumarasi == 4 && baharDersleri4Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.Contains(d, StringComparison.OrdinalIgnoreCase)))
				return 2; // Bahar

			// 4. sınıf için fallback: İlk yarı dersler Güz, ikinci yarı dersler Bahar
			if (sinifNumarasi == 4 && dersIndex >= 0)
			{
				return dersIndex < 8 ? 1 : 2; // İlk 8 ders Güz, son 7 ders Bahar
			}

			// Varsayılan: Güz dönemi
			return 1;
		}

		// Öğrencilerin AGNO'larını güncelle
		private async Task GuncelleOgrenciAGNOLariAsync(List<string> ogrenciIds)
		{
			foreach (var ogrenciId in ogrenciIds)
			{
				var ogrenci = await _userManager.FindByIdAsync(ogrenciId);
				if (ogrenci != null)
				{
					var agno = CalculateAGNO(ogrenciId);
					ogrenci.Ortalama = (decimal)agno;
					await _userManager.UpdateAsync(ogrenci);
				}
			}
		}

		// AGNO (Ağırlıklı Genel Not Ortalaması) hesaplama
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

			// Aynı ders için tekrar alınanları bul - en son not geçerli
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

			// AGNO hesapla: (Kredi × Harf notu katsayısı) toplamı / Toplam Kredi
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
	}
}