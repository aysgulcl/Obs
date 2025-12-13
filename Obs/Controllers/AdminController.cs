using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Obs.Models;
using Obs.Data;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Obs.Services;

namespace Obs.Controllers
{
	[Authorize(Roles = "Admin")]
	public class AdminController : Controller
	{
		private readonly UserManager<ApplicationUser> _userManager;
		private readonly ApplicationDbContext _context;
		private readonly SistemTarihiService _sistemTarihiService;

		public AdminController(UserManager<ApplicationUser> userManager, ApplicationDbContext context, SistemTarihiService sistemTarihiService)
		{
			_userManager = userManager;
			_context = context;
			_sistemTarihiService = sistemTarihiService;
		}

		public async Task<IActionResult> Index()
		{
			// Dummy dersleri sil (her zaman çalışsın)
			await DeleteDummyDerslerAsync();

			// 1. ve 2. sınıf derslerini otomatik ekle (eksik olanları)
			await EnsureBirVeIkiSinifDersleriAsync();

			// Sistem tarihini kontrol et ve öğrenci sınıflarını güncelle (sadece sistem tarihi değiştiğinde)
			// Bu kontrol SistemTarihiService içinde yapılıyor, burada çağırmaya gerek yok
			// await _sistemTarihiService.CheckAndUpdateOgrenciSiniflariAsync();

			// Aktif dönem bilgisini al (sistem tarihine göre)
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();

			// Seçmeli dersleri otomatik oluştur (3. ve 4. sınıf için)
			await EnsureSecmeliDerslerAsync(aktifYil, aktifDonem);

			// Onay bekleyen kullanıcıları getir (IsApproved = false olanlar)
			// Yeni kayıt olan tüm kullanıcılar buraya düşecek
			var pendingUsers = await _context.Users
				.Where(u => u.IsApproved == false)
				.OrderByDescending(u => u.Id)
				.ToListAsync();
			
			// Sistem tarihini ViewBag'e ekle
			var sistemTarihi = await _sistemTarihiService.GetSistemTarihiAsync();
			ViewBag.SistemTarihi = sistemTarihi;

			// Ders kayıt istatistikleri - Hangi dersi kaç öğrenci almış (anlık)
			// ÖNEMLİ: Regex kullanımı için önce verileri belleğe çek, sonra filtrele
			// Entity Framework Core Regex'i SQL'e çeviremez
			var tumDerslerDb = await _context.DersProgramlari
				.ToListAsync();
			
			var tumDersler = tumDerslerDb
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
				.ToList();

			// Müfredat panelindeki ders listesini al
			var mufredatDersleri = GetMufredatDersleri();

			// Test öğrencilerinin email listesini oluştur (ogrenci@obs.local ve ogrenci1@obs.local - ogrenci40@obs.local)
			var testOgrenciEmailListesi = new List<string> { "ogrenci@obs.local" };
			for (int i = 1; i <= 40; i++)
			{
				testOgrenciEmailListesi.Add($"ogrenci{i}@obs.local");
			}

			// Test öğrencilerinin ID'lerini al
			var testOgrenciIds = new List<string>();
			foreach (var email in testOgrenciEmailListesi)
			{
				var ogrenci = await _userManager.FindByEmailAsync(email);
				if (ogrenci != null)
				{
					testOgrenciIds.Add(ogrenci.Id);
				}
			}

			// TÜM öğrencileri al (yeni kayıt olanlar dahil)
			var tumOgrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			var tumOgrenciEmailListesi = tumOgrenciler.Select(o => o.Email).Where(e => !string.IsNullOrEmpty(e)).ToList();


			// Aktif dönemdeki tüm dersleri müfredattan oluştur (veritabanına bağımlı olmadan)
			// ÖNEMLİ: SADECE müfredatta tanımlı 30 kredilik dersleri göster!
			var krediHaritasiForStats = DefaultKrediHaritasi();
			var mufredatDersleriList = new List<DersProgrami>();
			
			foreach (var sinifKvp in mufredatDersleri)
			{
				var sinif = sinifKvp.Key;
				var sinifDersleri = sinifKvp.Value;
				var sinifNumarasi = ParseSinif(sinif);
				
				foreach (var dersAdi in sinifDersleri)
				{
					// Dersin müfredattaki dönemini kontrol et
					var mufredatDonem = GetDonemFromDersAdi(dersAdi, sinifNumarasi);
					
					// Sadece aktif dönemdeki dersleri ekle
					if (mufredatDonem != aktifDonem)
						continue;
					
					// Kredi bilgisini al - SADECE müfredatta tanımlı dersler (kredi > 0 olmalı)
					var kredi = 0;
					if (krediHaritasiForStats.ContainsKey(sinif) && krediHaritasiForStats[sinif].ContainsKey(dersAdi))
					{
						kredi = krediHaritasiForStats[sinif][dersAdi];
					}
					
					// Eğer müfredatta kredi tanımlı değilse, bu dersi atla (eski veri olabilir)
					if (kredi == 0)
						continue;
					
					// Seçmeli ders kontrolü
					// ÖNEMLİ: "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir, seçmeli değil!
					var isSecmeli = (dersAdi.Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) || 
					                 dersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase)) &&
					                !dersAdi.Contains("Seçmeli Tasarım", StringComparison.OrdinalIgnoreCase);
					
					// Veritabanında bu ders var mı kontrol et (SADECE müfredattaki ders adıyla eşleşen)
					// ÖNEMLİ: Donem kontrolünü kaldır, çünkü veritabanındaki Donem bilgisi yanlış olabilir
					var dbDers = tumDersler.FirstOrDefault(d => 
						d.Sinif == sinif && 
						d.DersAdi.Equals(dersAdi, StringComparison.OrdinalIgnoreCase));
					
					if (dbDers != null)
					{
						// Veritabanında varsa onu kullan, ama müfredattaki bilgileri kullan
						dbDers.Kredi = kredi; // Müfredattaki kredi bilgisini kullan
						dbDers.IsSecmeli = isSecmeli; // Müfredattaki seçmeli bilgisini kullan
						dbDers.Donem = aktifDonem; // Müfredattaki dönem bilgisini kullan (önemli!)
						mufredatDersleriList.Add(dbDers);
					}
					else
					{
						// Veritabanında yoksa müfredattan oluştur
						mufredatDersleriList.Add(new DersProgrami
						{
							Id = 0, // Geçici ID, istatistiklerde kullanılmayacak
							DersAdi = dersAdi,
							Sinif = sinif,
							Bolum = "Bilgisayar Mühendisliği",
							Donem = aktifDonem,
							Kredi = kredi,
							IsSecmeli = isSecmeli,
							Kontenjan = isSecmeli ? 50 : 0 // Varsayılan kontenjan
						});
					}
				}
			}
			
			// Duplicate'leri kaldır (aynı ders adı + sınıf + dönem)
			// SADECE müfredatta tanımlı dersler kalacak
			mufredatDersleriList = mufredatDersleriList
				.Where(d => {
					// Kredi kontrolü: Sadece müfredatta tanımlı dersler (kredi > 0)
					if (d.Kredi == 0)
						return false;
					
					// Müfredat kontrolü: Ders adı müfredatta olmalı
					var sinifNumarasi = ParseSinif(d.Sinif);
					if (!mufredatDersleri.ContainsKey(d.Sinif))
						return false;
					
					var mufredatList = mufredatDersleri[d.Sinif];
					return mufredatList.Contains(d.DersAdi, StringComparer.OrdinalIgnoreCase);
				})
				.GroupBy(d => new { d.DersAdi, d.Sinif, d.Bolum, d.Donem })
				.Select(g => g.First())
				.ToList();

			// Her ders için öğrenci sayısını hesapla (aktif dönem) - SADECE DERS ALMA İŞLEMİNİ TAMAMLAYAN TEST ÖĞRENCİLERİ
			var dersKayitIstatistikleri = new List<object>();
			var dersProgramiIdMap = new Dictionary<string, int>(); // Ders adı + sınıf + dönem -> DersProgramiId
			
			// Tanımlı seçmeli ders isimlerini topla (sadece GetSecmeliDersIsimleri'nde tanımlı olanlar)
			var tanimliSecmeliDersIsimleri = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var sinif in new[] { "3. Sınıf", "4. Sınıf" })
			{
				foreach (var donem in new[] { 1, 2 })
				{
					var secmeliDersIsimleri = GetSecmeliDersIsimleri(sinif, donem);
					foreach (var grup in secmeliDersIsimleri)
					{
						foreach (var dersAdi in grup)
						{
							tanimliSecmeliDersIsimleri.Add(dersAdi);
						}
					}
				}
			}
			
			// Veritabanındaki seçmeli dersleri al (3. ve 4. sınıf için)
			// SADECE tanımlı olan seçmeli dersleri al
			var secmeliDerslerDb = await _context.DersProgramlari
				.Where(d => d.IsSecmeli && 
				           (d.Sinif == "3. Sınıf" || d.Sinif == "4. Sınıf") &&
				           tanimliSecmeliDersIsimleri.Contains(d.DersAdi))
				.OrderBy(d => d.Sinif)
				.ThenBy(d => d.SecmeliGrupId)
				.ThenBy(d => d.DersAdi)
				.ToListAsync();
			
			// Generic seçmeli ders isimlerini filtrele (Seçmeli Ders I, Seçmeli Ders II, vb. gösterilmeyecek)
			var genericSecmeliDersIsimleri = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"Seçmeli Ders I", "Seçmeli Ders II", "Seçmeli Ders III", "Seçmeli Ders IV",
				"Seçmeli Ders V", "Seçmeli Ders VI", "Seçmeli Ders VII"
			};
			
			// Zorunlu dersleri ekle
			foreach (var ders in mufredatDersleriList)
			{
				// Sadece zorunlu dersleri ekle (seçmeli dersler zaten grup halinde eklendi)
				if (ders.IsSecmeli)
				{
					continue; // Seçmeli dersleri atla, zaten grup halinde eklendi
				}
				
				// Dersin müfredattaki dönemini al (veritabanındaki dönem bilgisine güvenme!)
				var sinifNumarasi = ParseSinif(ders.Sinif);
				var mufredatDonem = GetDonemFromDersAdi(ders.DersAdi, sinifNumarasi);
				
				// Ders programı ID'sini map'e ekle (kontenjan güncelleme için)
				var key = $"{ders.DersAdi}_{ders.Sinif}_{mufredatDonem}";
				dersProgramiIdMap[key] = ders.Id;

				// Bu derse kayıtlı tüm öğrencileri say (ders alma işlemini tamamlamış olmasına bakmadan)
				// Öğrenci sayısı, öğrenciler ders alma işlemini yapıp dersi kaydettiyse ona göre artıyor
				// ÖNEMLİ: Her zaman ders adına göre say, ID'ye güvenme çünkü müfredattan oluşturulan derslerin ID'si 0 olabilir
				// ÖNEMLİ: Veritabanındaki Donem bilgisine güvenme, müfredattaki dönem bilgisini kullan
				int ogrenciSayisi = 0;
				
				// Ders adına göre tüm DersProgrami ID'lerini bul (Donem kontrolü yapmadan, çünkü veritabanındaki Donem yanlış olabilir)
				var dersProgramiIds = await _context.DersProgramlari
					.Where(dp => dp.DersAdi == ders.DersAdi && 
					            dp.Sinif == ders.Sinif && 
					            dp.Bolum == ders.Bolum)
					.Select(dp => dp.Id)
					.ToListAsync();
				
				if (dersProgramiIds.Any())
				{
					// Bu derslere kayıtlı tüm öğrencileri say (sadece aktif dönemdeki kayıtları say)
					ogrenciSayisi = await _context.OgrenciDersKayitlari
						.Where(k => dersProgramiIds.Contains(k.DersProgramiId) && 
						           k.AkademikYil == aktifYil && 
						           k.Donem == aktifDonem)
						.Select(k => k.StudentId)
						.Distinct()
						.CountAsync();
				}

				dersKayitIstatistikleri.Add(new
				{
					DersAdi = ders.DersAdi,
					Sinif = ders.Sinif,
					Donem = mufredatDonem == 1 ? "Güz" : "Bahar", // Müfredattaki dönemi kullan
					Kredi = ders.Kredi,
					IsSecmeli = ders.IsSecmeli,
					Kontenjan = ders.IsSecmeli ? ders.Kontenjan : 0, // Zorunlu dersler için kontenjan 0 (sınırsız)
					OgrenciSayisi = ogrenciSayisi,
					DoluOran = ders.IsSecmeli && ders.Kontenjan > 0 ? (double)ogrenciSayisi / ders.Kontenjan * 100 : 0, // Sadece seçmeli dersler için doluluk oranı
					DersProgramiId = ders.IsSecmeli ? ders.Id : 0,
					SecmeliDersSecenekleri = (List<string>)null // Zorunlu dersler için null
				});
			}
			
			// Seçmeli dersleri grup halinde ekle
			// Sadece aktif dönemdeki seçmeli dersleri grupla
			var aktifSecmeliDersler = secmeliDerslerDb
				.Where(d => d.Donem == aktifDonem)
				.ToList();
			
			// Seçmeli dersleri sınıf ve grup ID'sine göre grupla
			var secmeliDersGruplari = aktifSecmeliDersler
				.Where(d => d.SecmeliGrupId.HasValue)
				.GroupBy(d => new { d.Sinif, d.SecmeliGrupId })
				.ToList();
			
			// Her grup için seçmeli ders grubu oluştur
			foreach (var grup in secmeliDersGruplari)
			{
				var sinif = grup.Key.Sinif;
				var grupId = grup.Key.SecmeliGrupId.Value;
				var grupDersleri = grup.ToList();
				
				if (grupDersleri.Count != 2)
					continue; // Her grupta 2 ders olmalı
				
				// Seçmeli ders grubu adını belirle
				var sinifNumarasi = ParseSinif(sinif);
				int secmeliDersNumarasi = 0;
				if (sinifNumarasi == 3)
				{
					secmeliDersNumarasi = aktifDonem == 1 ? grupId : grupId + 3; // Güz: I, II, III | Bahar: IV, V, VI
				}
				else if (sinifNumarasi == 4)
				{
					secmeliDersNumarasi = aktifDonem == 1 ? grupId + 6 : grupId + 9; // Güz: VII, VIII, IX | Bahar: X, XI, XII
				}
				
				var secmeliDersGrubuAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(secmeliDersNumarasi)}";
				var donemAdi = aktifDonem == 1 ? "Güz" : "Bahar";
				
				// Grubun toplam öğrenci sayısını hesapla (her iki ders için)
				var grupDersProgramiIds = grupDersleri.Select(d => d.Id).ToList();
				var grupOgrenciSayisi = await _context.OgrenciDersKayitlari
					.Where(k => grupDersProgramiIds.Contains(k.DersProgramiId) && 
					           k.AkademikYil == aktifYil && 
					           k.Donem == aktifDonem)
					.Select(k => k.StudentId)
					.Distinct()
					.CountAsync();
				
				// Grubun kontenjanını hesapla (her iki dersin kontenjanı aynı olmalı)
				var grupKontenjan = grupDersleri.First().Kontenjan;
				
				// Grubun doluluk oranını hesapla
				var grupDoluOran = grupKontenjan > 0 ? (double)grupOgrenciSayisi / grupKontenjan * 100 : 0;
				
				dersKayitIstatistikleri.Add(new
				{
					DersAdi = secmeliDersGrubuAdi,
					Sinif = sinif,
					Donem = donemAdi,
					Kredi = grupDersleri.First().Kredi, // Her ders 3 kredi
					IsSecmeli = true,
					Kontenjan = grupKontenjan,
					OgrenciSayisi = grupOgrenciSayisi,
					DoluOran = grupDoluOran,
					DersProgramiId = 0, // Grup için ID yok
					SecmeliDersSecenekleri = grupDersleri.Select(d => d.DersAdi).ToList() // Alt seçenekler
				});
			}


			ViewBag.DersProgramiIdMap = dersProgramiIdMap;

			// Ders adı ve sınıfa göre grupla (her ders sadece aktif dönemde görünecek)
			// ÖNEMLİ: Sadece aktif dönemdeki dersleri göster (müfredat kontrolü yapıldı)
			var gruplanmisIstatistikler = dersKayitIstatistikleri
				.Where(d => {
					var dersAdi = ((dynamic)d).DersAdi?.ToString() ?? "";
					var donem = ((dynamic)d).Donem?.ToString() ?? "";
					var sinif = ((dynamic)d).Sinif?.ToString() ?? "";
					var isSecmeli = ((dynamic)d).IsSecmeli ?? false;
					
					// Seçmeli dersler için sadece dönem kontrolü yap (GetDonemFromDersAdi çalışmayabilir)
					if (isSecmeli)
					{
						// Dönem kontrolü: Sadece aktif dönemdeki seçmeli dersleri göster
						return donem == (aktifDonem == 1 ? "Güz" : "Bahar");
					}
					
					// Zorunlu dersler için normal kontroller
					// 3. sınıf Bahar derslerinin Güz döneminde gösterilmemesini garanti et
					if (aktifDonem == 1 && sinif.Contains("3. Sınıf", StringComparison.OrdinalIgnoreCase))
					{
						var sinifNumarasi = ParseSinif(sinif);
						var mufredatDonem = GetDonemFromDersAdi(dersAdi, sinifNumarasi);
						
						// Eğer müfredatta bu ders Bahar dönemindeyse, Güz döneminde gösterme
						if (mufredatDonem == 2)
							return false;
					}
					
					// "Otomata Teorisi" gibi Bahar dönemindeki derslerin Güz döneminde gösterilmemesini garanti et
					if (aktifDonem == 1 && dersAdi.Contains("Otomata Teorisi", StringComparison.OrdinalIgnoreCase))
					{
						return false;
					}
					
					// "Kontrol Sistemleri" ve "Algoritmaların Tasarımı ve Analizi" Bahar dönemi dersleri
					if (aktifDonem == 1 && (dersAdi.Contains("Kontrol Sistemleri", StringComparison.OrdinalIgnoreCase) || 
					                         dersAdi.Contains("Algoritmaların Tasarımı ve Analizi", StringComparison.OrdinalIgnoreCase)))
					{
						return false;
					}
					
					// Dönem kontrolü: Sadece aktif dönemdeki dersleri göster
					return donem == (aktifDonem == 1 ? "Güz" : "Bahar");
				})
				.GroupBy(d => new { 
					((dynamic)d).DersAdi, 
					((dynamic)d).Sinif,
					((dynamic)d).IsSecmeli  // Seçmeli ve zorunlu dersleri ayırmak için IsSecmeli'yi de ekle
				})
				.Select(g => new
				{
					DersAdi = g.Key.DersAdi,
					Sinif = g.Key.Sinif,
					IsSecmeli = g.Key.IsSecmeli,
					Donemler = g.Select(d => new
					{
						Donem = ((dynamic)d).Donem,
						OgrenciSayisi = ((dynamic)d).OgrenciSayisi,
						Kontenjan = ((dynamic)d).Kontenjan,
						DoluOran = ((dynamic)d).DoluOran,
						IsSecmeli = ((dynamic)d).IsSecmeli,
						Kredi = ((dynamic)d).Kredi,
						DersProgramiId = ((dynamic)d).DersProgramiId,
						SecmeliDersSecenekleri = ((dynamic)d).SecmeliDersSecenekleri != null 
							? ((List<string>)((dynamic)d).SecmeliDersSecenekleri) 
							: null
					}).ToList(),
					ToplamOgrenciSayisi = g.Sum(d => ((dynamic)d).OgrenciSayisi)
				})
				.OrderBy(d => d.Sinif)
				.ThenBy(d => d.DersAdi)
				.ToList();

			ViewBag.PendingUsers = pendingUsers;
			ViewBag.DersKayitIstatistikleri = gruplanmisIstatistikler;
			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
			return View();
		}

	[HttpPost]
	[ValidateAntiForgeryToken]
	public async Task<IActionResult> ApproveUser(string userId, string role, string? ad, string? soyad)
	{
		if (string.IsNullOrEmpty(userId))
		{
			TempData["Error"] = "Kullanıcı bulunamadı.";
			return RedirectToAction("Index");
		}

		if (string.IsNullOrEmpty(role) || (role != "Ogrenci" && role != "Ogretmen"))
		{
			TempData["Error"] = "Lütfen geçerli bir rol seçiniz (Öğrenci veya Öğretmen).";
			return RedirectToAction("Index");
		}

		var user = await _userManager.FindByIdAsync(userId);
		if (user == null)
		{
			TempData["Error"] = "Kullanıcı bulunamadı.";
			return RedirectToAction("Index");
		}

		// Hem öğrenci hem öğretmen için ad ve soyad zorunlu (kullanıcının kayıt sırasında girdiği bilgiler)
		if (string.IsNullOrWhiteSpace(user.Ad))
		{
			TempData["Error"] = "Kullanıcının ad bilgisi bulunmamaktadır. Kayıt sırasında ad bilgisi girilmesi gerekmektedir.";
			return RedirectToAction("Index");
		}
		if (string.IsNullOrWhiteSpace(user.Soyad))
		{
			TempData["Error"] = "Kullanıcının soyad bilgisi bulunmamaktadır. Kayıt sırasında soyad bilgisi girilmesi gerekmektedir.";
			return RedirectToAction("Index");
		}

		// Ad ve soyad bilgileri kullanıcının kayıt sırasında girdiği bilgilerden alınır (admin yazmaz)
		// Bu bilgiler zaten user.Ad ve user.Soyad'da mevcut, değiştirmeye gerek yok

		// Öğrenci rolü için varsayılan sınıf ve bölüm bilgilerini ayarla
		if (role == "Ogrenci")
		{
			// Yeni öğrenciler direkt 1. sınıf olarak başlamalı
			if (string.IsNullOrWhiteSpace(user.Sinif))
			{
				user.Sinif = "1. Sınıf";
			}
			// Bölüm bilgisi yoksa varsayılan olarak Bilgisayar Mühendisliği
			if (string.IsNullOrWhiteSpace(user.Bolum))
			{
				user.Bolum = "Bilgisayar Mühendisliği";
			}
		}

		// Kullanıcıyı onayla
		user.IsApproved = true;
		var updateResult = await _userManager.UpdateAsync(user);

		if (updateResult.Succeeded)
		{
			// Mevcut rolleri temizle (Admin hariç)
			var currentRoles = await _userManager.GetRolesAsync(user);
			foreach (var currentRole in currentRoles)
			{
				if (currentRole != "Admin")
				{
					await _userManager.RemoveFromRoleAsync(user, currentRole);
				}
			}

			// Yeni rolü ata
			await _userManager.AddToRoleAsync(user, role);

			TempData["Success"] = $"Kullanıcı {user.Email} başarıyla onaylandı ve {role} rolü atandı.";
		}
		else
		{
			TempData["Error"] = "Kullanıcı onaylanırken bir hata oluştu.";
		}

		return RedirectToAction("Index");
	}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> RejectUser(string userId)
		{
			if (string.IsNullOrEmpty(userId))
			{
				TempData["Error"] = "Kullanıcı bulunamadı.";
				return RedirectToAction("Index");
			}

			var user = await _userManager.FindByIdAsync(userId);
			if (user == null)
			{
				TempData["Error"] = "Kullanıcı bulunamadı.";
				return RedirectToAction("Index");
			}

			// Kullanıcıyı sil
			var deleteResult = await _userManager.DeleteAsync(user);
			if (deleteResult.Succeeded)
			{
				TempData["Success"] = $"Kullanıcı {user.Email} başarıyla reddedildi ve silindi.";
			}
			else
			{
				TempData["Error"] = "Kullanıcı silinirken bir hata oluştu.";
			}

			return RedirectToAction("Index");
		}

		// Ders Programı Yönetimi
		public async Task<IActionResult> DersProgrami()
		{
			await EnsureDefaultKredilerAsync();

			// Aktif dönemi al
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();

			// Müfredat panelindeki ders listesini al
			var mufredatDersleri = GetMufredatDersleri();

			// Eski dummy dersleri sil (Ders 1.2, 1.3, 2.1, "1. Sınıf Ders 1-1" gibi)
			var tumDerslerDb = await _context.DersProgramlari.ToListAsync();
			var eskiDersler = tumDerslerDb
				.Where(d => d.DersAdi.StartsWith("Ders ") || 
				           (d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) ||
				           Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını da sil
				.ToList();

			if (eskiDersler.Any())
			{
				// Önce bu derslere kayıtlı öğrenci kayıtlarını sil
				var eskiDersIds = eskiDersler.Select(d => d.Id).ToList();
				var eskiKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => eskiDersIds.Contains(k.DersProgramiId))
					.ToListAsync();
				
				if (eskiKayitlar.Any())
				{
					_context.OgrenciDersKayitlari.RemoveRange(eskiKayitlar);
				}
				
				_context.DersProgramlari.RemoveRange(eskiDersler);
				await _context.SaveChangesAsync();
			}

			var tumDersler = await _context.DersProgramlari
				.OrderBy(d => d.Bolum)
				.ThenBy(d => d.Sinif)
				.ThenBy(d => d.Gun)
				.ThenBy(d => d.Saat)
				.ToListAsync();

			// Sadece müfredat panelindeki dersleri ve gün/saat bilgisi olan dersleri filtrele
			// (Sadece admin tarafından programlanmış dersler)
			var dersProgramlari = tumDersler
				.Where(d => mufredatDersleri.ContainsKey(d.Sinif) && 
				           mufredatDersleri[d.Sinif].Contains(d.DersAdi) &&
				           !string.IsNullOrEmpty(d.Gun) && 
				           !string.IsNullOrEmpty(d.Saat))
				.ToList();

			// Öğretmenleri getir
			var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
			ViewBag.Ogretmenler = ogretmenler;
			ViewBag.AktifDonem = aktifDonem;
			ViewBag.AktifYil = aktifYil;

			ViewBag.DersProgramlari = dersProgramlari;
			return View();
		}

		// 1. sınıf hariç tüm sınıfların ders programlarını sil
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> BirinciSinifHaricDersProgramlariniSil()
		{
			try
			{
				// 1. sınıf hariç tüm sınıfların ders programlarını bul
				var silinecekDersler = await _context.DersProgramlari
					.Where(d => d.Sinif != "1. Sınıf" && 
					           (d.Sinif == "2. Sınıf" || d.Sinif == "3. Sınıf" || d.Sinif == "4. Sınıf"))
					.ToListAsync();

				if (!silinecekDersler.Any())
				{
					TempData["Info"] = "Silinecek ders programı bulunamadı.";
					return RedirectToAction("DersProgrami");
				}

				var silinenDersSayisi = silinecekDersler.Count;
				var silinenDersIds = silinecekDersler.Select(d => d.Id).ToList();

				// Bu derslere kayıtlı öğrenci kayıtlarını kontrol et
				var ogrenciKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => silinenDersIds.Contains(k.DersProgramiId))
					.ToListAsync();

				var silinenKayitSayisi = 0;
				if (ogrenciKayitlari.Any())
				{
					// Öğrenci kayıtlarını sil
					_context.OgrenciDersKayitlari.RemoveRange(ogrenciKayitlari);
					silinenKayitSayisi = ogrenciKayitlari.Count;
				}

				// Bu derslere ait sınav tarihlerini sil
				var sinavTarihleri = await _context.SinavTarihleri
					.Where(s => silinenDersIds.Contains(s.DersProgramiId))
					.ToListAsync();

				if (sinavTarihleri.Any())
				{
					_context.SinavTarihleri.RemoveRange(sinavTarihleri);
				}

				// Ders programlarını sil
				_context.DersProgramlari.RemoveRange(silinecekDersler);
				await _context.SaveChangesAsync();

				TempData["Success"] = $"1. sınıf hariç tüm sınıfların ders programları silindi. {silinenDersSayisi} ders programı, {silinenKayitSayisi} öğrenci kaydı ve {sinavTarihleri.Count} sınav tarihi silindi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Ders programları silinirken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("DersProgrami");
		}

		// Tüm ders programlarını kalıcı olarak sil
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> TumDersProgramlariniSil()
		{
			try
			{
				// Tüm ders programlarını bul
				var tumDersler = await _context.DersProgramlari.ToListAsync();

				if (!tumDersler.Any())
				{
					TempData["Info"] = "Silinecek ders programı bulunamadı.";
					return RedirectToAction("DersProgrami");
				}

				var silinenDersSayisi = tumDersler.Count;
				var silinenDersIds = tumDersler.Select(d => d.Id).ToList();

				// Bu derslere kayıtlı öğrenci kayıtlarını kontrol et
				var ogrenciKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => silinenDersIds.Contains(k.DersProgramiId))
					.ToListAsync();

				var silinenKayitSayisi = 0;
				if (ogrenciKayitlari.Any())
				{
					// Öğrenci kayıtlarını sil
					_context.OgrenciDersKayitlari.RemoveRange(ogrenciKayitlari);
					silinenKayitSayisi = ogrenciKayitlari.Count;
				}

				// Bu derslere ait sınav tarihlerini sil
				var sinavTarihleri = await _context.SinavTarihleri
					.Where(s => silinenDersIds.Contains(s.DersProgramiId))
					.ToListAsync();

				var silinenSinavSayisi = 0;
				if (sinavTarihleri.Any())
				{
					_context.SinavTarihleri.RemoveRange(sinavTarihleri);
					silinenSinavSayisi = sinavTarihleri.Count;
				}

				// Ders programlarını sil
				_context.DersProgramlari.RemoveRange(tumDersler);
				await _context.SaveChangesAsync();

				TempData["Success"] = $"Tüm ders programları kalıcı olarak silindi. {silinenDersSayisi} ders programı, {silinenKayitSayisi} öğrenci kaydı ve {silinenSinavSayisi} sınav tarihi silindi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Ders programları silinirken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("DersProgrami");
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
					"Seçmeli Ders I", "Seçmeli Ders II", "Seçmeli Ders III",
					// 6. Yarıyıl (Bahar) - Zorunlu
					"Algoritmaların Tasarımı ve Analizi", "Bilgisayar Ağları", "Paralel Programlamaya Giriş", "Kontrol Sistemleri",
					// 6. Yarıyıl (Bahar) - Seçmeli
					"Seçmeli Ders IV", "Seçmeli Ders V", "Seçmeli Ders VI"
				},
				["4. Sınıf"] = new List<string>
				{
					// 7. Yarıyıl (Güz) - Zorunlu
					"İş Sağlığı ve Güvenliği I", "Seçmeli Tasarım I", "Mobil Programlama",
					"Bilgisayar Grafiği", "Mühendislik Ekonomisine Giriş",
					// 7. Yarıyıl (Güz) - Seçmeli
					"Seçmeli Ders VII", "Seçmeli Ders VIII", "Seçmeli Ders IX",
					// 8. Yarıyıl (Bahar) - Zorunlu
					"Seçmeli Tasarım II", "Staj", "Bilgisayar Müh. Lab", "Bilgisayar Müh. Uygulamaları",
					// 8. Yarıyıl (Bahar) - Seçmeli
					"Seçmeli Ders X", "Seçmeli Ders XI", "Seçmeli Ders XII"
				}
			};

			// HashSet'e çevir (daha hızlı lookup için)
			return mufredat.ToDictionary(
				kvp => kvp.Key,
				kvp => new HashSet<string>(kvp.Value, StringComparer.OrdinalIgnoreCase)
			);
		}

		// Sınıfa özel ders listesi
		private List<string> GetDerslerBySinif(string sinif)
		{
			return sinif switch
			{
				"1. Sınıf" => new List<string>
				{
					"Matematik I",
					"Fizik I",
					"Kimya",
					"Bilgisayar Bilimlerine Giriş",
					"Programlamaya Giriş",
					"İngilizce I",
					"Türk Dili I",
					"Atatürk İlkeleri ve İnkılap Tarihi I"
				},
				"2. Sınıf" => new List<string>
				{
					"Matematik II",
					"Fizik II",
					"Veri Yapıları",
					"Nesne Yönelimli Programlama",
					"Algoritmalar",
					"İngilizce II",
					"Türk Dili II",
					"Atatürk İlkeleri ve İnkılap Tarihi II",
					"Lineer Cebir"
				},
				"3. Sınıf" => new List<string>
				{
					"Veritabanı Sistemleri",
					"Yazılım Mühendisliği",
					"Bilgisayar Ağları",
					"İşletim Sistemleri",
					"Web Programlama",
					"Mobil Programlama",
					"Bilgisayar Grafikleri",
					"Ayrık Matematik"
				},
				"4. Sınıf" => new List<string>
				{
					"Bitirme Projesi",
					"Yazılım Proje Yönetimi",
					"Güvenlik ve Kriptografi",
					"Makine Öğrenmesi",
					"İnsan Bilgisayar Etkileşimi",
					"Yapay Zeka",
					"Dağıtık Sistemler",
					"Staj"
				},
				_ => new List<string>()
			};
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersProgramiEkle(DersProgrami model)
		{
			if (model.Donem != 1 && model.Donem != 2)
			{
				ModelState.AddModelError(nameof(model.Donem), "Dönem 1 veya 2 olmalıdır.");
			}

			// Müfredat kontrolü: Sadece müfredatta olan dersler eklenebilir
			var mufredatDersleri = GetMufredatDersleri();
			if (!string.IsNullOrWhiteSpace(model.Sinif) && !string.IsNullOrWhiteSpace(model.DersAdi))
			{
				if (!mufredatDersleri.ContainsKey(model.Sinif) || 
				    !mufredatDersleri[model.Sinif].Contains(model.DersAdi))
				{
					ModelState.AddModelError(nameof(model.DersAdi), 
						$"'{model.DersAdi}' dersi {model.Sinif} müfredatında bulunmamaktadır. Lütfen müfredatta olan bir ders seçin.");
					TempData["Error"] = $"'{model.DersAdi}' dersi {model.Sinif} müfredatında bulunmamaktadır. Lütfen müfredatta olan bir ders seçin.";
					return RedirectToAction("DersProgrami");
				}
			}

			// Seçmeli ders kontrolü: Sadece 3. ve 4. sınıflar için seçmeli ders olabilir
			if (model.IsSecmeli && (model.Sinif == "1. Sınıf" || model.Sinif == "2. Sınıf"))
			{
				ModelState.AddModelError(nameof(model.IsSecmeli), "Seçmeli dersler sadece 3. ve 4. sınıflar için tanımlanabilir.");
				model.IsSecmeli = false; // Zorla false yap
			}

			// Kontenjan kontrolü: Sadece seçmeli dersler için kontenjan gereklidir
			if (model.IsSecmeli)
			{
				if (model.Kontenjan <= 0)
				{
					model.Kontenjan = 30; // Varsayılan kontenjan
				}
				// Seçmeli dersler için kredi her zaman 3 olmalı (değiştirilemez)
				model.Kredi = 3;
			}
			else
			{
				// Zorunlu dersler için kontenjan 0 (sınırsız)
				model.Kontenjan = 0;
				
				// Zorunlu dersler için kredi kontrolü
				if (model.Kredi <= 0)
				{
					model.Kredi = GetDefaultKredi(model.Sinif, model.DersAdi);
				}
			}

			if (string.IsNullOrWhiteSpace(model.Bolum))
			{
				model.Bolum = "Bilgisayar Mühendisliği";
			}

			// Öğretmen ataması: Öğretmen Yönetimi sayfasından atanan öğretmeni bul
			// Ders Programı eklerken, seçilen ders için (Sinif + DersAdi + Donem) zaten bir öğretmen ataması var mı kontrol et
			if (string.IsNullOrWhiteSpace(model.OgretmenId) && 
			    !string.IsNullOrWhiteSpace(model.Sinif) && 
			    !string.IsNullOrWhiteSpace(model.DersAdi) && 
			    model.Donem > 0)
			{
				// Bu ders için öğretmen yönetiminden atanmış öğretmen var mı?
				var atanmisDers = await _context.DersProgramlari
					.FirstOrDefaultAsync(d => d.Bolum == model.Bolum && 
					                          d.Sinif == model.Sinif && 
					                          d.DersAdi == model.DersAdi && 
					                          d.Donem == model.Donem &&
					                          !string.IsNullOrEmpty(d.OgretmenId));

				if (atanmisDers != null)
				{
					// Öğretmen Yönetimi sayfasından atanmış öğretmeni kullan
					model.OgretmenId = atanmisDers.OgretmenId;
					// ModelState'den OgretmenId hatasını kaldır (çünkü artık dolu)
					ModelState.Remove(nameof(model.OgretmenId));
				}
				else
				{
					// Öğretmen ataması yoksa hata ver
					TempData["Error"] = $"'{model.DersAdi}' dersi için öğretmen ataması bulunamadı. Lütfen önce 'Öğretmen Yönetimi' sayfasından bu dersi bir öğretmene atayın.";
					return RedirectToAction("DersProgrami");
				}
			}
			else if (!string.IsNullOrWhiteSpace(model.OgretmenId))
			{
				// OgretmenId zaten doluysa ModelState'den hatayı kaldır
				ModelState.Remove(nameof(model.OgretmenId));
			}

			// ModelState hatalarını kontrol et ve detaylı hata mesajı oluştur
			if (!ModelState.IsValid)
			{
				var hatalar = ModelState
					.Where(x => x.Value.Errors.Count > 0)
					.SelectMany(x => x.Value.Errors.Select(e => $"{x.Key}: {e.ErrorMessage}"))
					.ToList();
				
				TempData["Error"] = $"Form doğrulama hatası: {string.Join(", ", hatalar)}";
				return RedirectToAction("DersProgrami");
			}

			if (ModelState.IsValid)
			{
				// Aynı ders için (Sınıf + Ders Adı + Dönem + Öğretmen) zaten bir kayıt var mı kontrol et
				// Eğer varsa, Gun ve Saat bilgilerini güncelle (yeni kayıt oluşturma)
				var mevcutDersProgrami = await _context.DersProgramlari
					.FirstOrDefaultAsync(d => d.Bolum == model.Bolum && 
					                          d.Sinif == model.Sinif && 
					                          d.DersAdi == model.DersAdi && 
					                          d.Donem == model.Donem &&
					                          d.OgretmenId == model.OgretmenId);

				if (mevcutDersProgrami != null)
				{
					// Mevcut kaydı güncelle (Gun ve Saat bilgilerini ekle/güncelle)
					mevcutDersProgrami.Gun = model.Gun;
					mevcutDersProgrami.Saat = model.Saat;
					await _context.SaveChangesAsync();
					TempData["Success"] = "Ders programı başarıyla güncellendi.";
				}
				else
				{
					// Yeni kayıt oluştur
					_context.DersProgramlari.Add(model);
					await _context.SaveChangesAsync();
					TempData["Success"] = "Ders programı başarıyla eklendi.";
				}
			}
			else
			{
				TempData["Error"] = "Lütfen tüm alanları doğru şekilde doldurun.";
			}

			return RedirectToAction("DersProgrami");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersProgramiSil(int id)
		{
			var dersProgrami = await _context.DersProgramlari.FindAsync(id);
			if (dersProgrami == null)
			{
				TempData["Error"] = "Ders programı bulunamadı.";
				return RedirectToAction("DersProgrami");
			}

			// Önce bu derse kayıtlı öğrenci kayıtlarını kontrol et
			var ogrenciKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.DersProgramiId == id)
				.ToListAsync();

			if (ogrenciKayitlari.Any())
			{
				TempData["Error"] = "Bu ders programına kayıtlı öğrenciler bulunduğu için silinemez. Önce öğrenci kayıtlarını silin.";
				return RedirectToAction("DersProgrami");
			}

			_context.DersProgramlari.Remove(dersProgrami);
			await _context.SaveChangesAsync();
			TempData["Success"] = "Ders programı başarıyla silindi.";

			return RedirectToAction("DersProgrami");
		}

		private int GetDefaultKredi(string sinif, string dersAdi)
		{
			if (string.IsNullOrWhiteSpace(sinif) || string.IsNullOrWhiteSpace(dersAdi))
			{
				return 3;
			}

			var krediMap = DefaultKrediHaritasi();
			if (krediMap.TryGetValue(sinif, out var dersler) && dersler.TryGetValue(dersAdi, out var kredi))
			{
				return kredi;
			}

			return 3;
		}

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
					["Seçmeli Ders III"] = 3,
					// 6. Yarıyıl (Bahar) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					["Algoritmaların Tasarımı ve Analizi"] = 5,
					["Bilgisayar Ağları"] = 6,
					["Paralel Programlamaya Giriş"] = 5,
					["Kontrol Sistemleri"] = 5,
					// 6. Yarıyıl (Bahar) - Seçmeli
					["Seçmeli Ders IV"] = 3,
					["Seçmeli Ders V"] = 3,
					["Seçmeli Ders VI"] = 3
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
					["Seçmeli Ders VII"] = 3,
					["Seçmeli Ders VIII"] = 3,
					["Seçmeli Ders IX"] = 3,
					// 8. Yarıyıl (Bahar) - Zorunlu + Seçmeli = 30 kredi
					["Seçmeli Tasarım II"] = 6,
					["Staj"] = 6,
					["Bilgisayar Müh. Lab"] = 3,
					["Bilgisayar Müh. Uygulamaları"] = 6,
					// 8. Yarıyıl (Bahar) - Seçmeli
					["Seçmeli Ders X"] = 3,
					["Seçmeli Ders XI"] = 3,
					["Seçmeli Ders XII"] = 3
				}
			};
		}

		// Sınav Tarihi Yönetimi
		public async Task<IActionResult> SinavTarihleri()
		{
			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();

			// Müfredat panelindeki ders listesini al
			var mufredatDersleri = GetMufredatDersleri();
			var krediHaritasi = DefaultKrediHaritasi();

			// Önce tüm dersleri belleğe çek (Donem kontrolü yapmadan)
			var tumDerslerDb = await _context.DersProgramlari
				.ToListAsync();

			// Müfredattan aktif dönemdeki dersleri oluştur
			var mufredatDersleriList = new List<DersProgrami>();
			
			foreach (var sinifKvp in mufredatDersleri)
			{
				var sinif = sinifKvp.Key;
				var sinifNumarasi = ParseSinif(sinif);
				
				foreach (var dersAdi in sinifKvp.Value)
				{
					// Dersin müfredattaki dönemini kontrol et
					var mufredatDonem = GetDonemFromDersAdi(dersAdi, sinifNumarasi);
					
					// Sadece aktif dönemdeki dersleri ekle
					if (mufredatDonem != aktifDonem)
						continue;
					
					// Kredi bilgisini al
					if (!krediHaritasi.ContainsKey(sinif) || !krediHaritasi[sinif].ContainsKey(dersAdi))
						continue;
					
					var kredi = krediHaritasi[sinif][dersAdi];
					var isSecmeli = dersAdi.Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) || 
					                 dersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase);
					
					// Veritabanında bu ders var mı kontrol et (Donem kontrolü yapmadan, sadece ders adı ve sınıf)
					var dbDers = tumDerslerDb.FirstOrDefault(d => 
						d.Sinif == sinif && 
						d.DersAdi.Equals(dersAdi, StringComparison.OrdinalIgnoreCase));
					
					if (dbDers != null)
					{
						// Veritabanında varsa onu kullan, müfredattaki bilgileri güncelle
						dbDers.Kredi = kredi;
						dbDers.IsSecmeli = isSecmeli;
						dbDers.Donem = aktifDonem; // Müfredattaki dönem bilgisini kullan
						mufredatDersleriList.Add(dbDers);
					}
					else
					{
						// Veritabanında yoksa müfredattan oluştur
						mufredatDersleriList.Add(new DersProgrami
						{
							Id = 0, // Geçici ID
							DersAdi = dersAdi,
							Sinif = sinif,
							Bolum = "Bilgisayar Mühendisliği",
							Donem = aktifDonem,
							Kredi = kredi,
							IsSecmeli = isSecmeli
						});
					}
				}
			}
			
			// Duplicate'leri kaldır (aynı ders adı + sınıf)
			mufredatDersleriList = mufredatDersleriList
				.GroupBy(d => new { d.DersAdi, d.Sinif })
				.Select(g => g.First())
				.OrderBy(d => d.Sinif)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Tüm sınav tarihlerini getir
			var tumSinavTarihleri = await _context.SinavTarihleri
				.ToListAsync();
			
			// Tüm ders programı ID'lerini önceden hazırla (ders adına göre)
			var dersAdiToIdsMap = new Dictionary<string, List<int>>();
			foreach (var ders in mufredatDersleriList)
			{
				var key = $"{ders.DersAdi}_{ders.Sinif}_{ders.Bolum}";
				if (!dersAdiToIdsMap.ContainsKey(key))
				{
					var ids = new List<int>();
					if (ders.Id > 0)
					{
						ids.Add(ders.Id);
					}
					else
					{
						// Veritabanında bu ders adına sahip tüm dersleri bul
						var dbDersler = tumDerslerDb
							.Where(dp => dp.DersAdi == ders.DersAdi && 
							            dp.Sinif == ders.Sinif && 
							            dp.Bolum == ders.Bolum)
							.Select(dp => dp.Id)
							.ToList();
						ids.AddRange(dbDersler);
					}
					dersAdiToIdsMap[key] = ids;
				}
			}
			
			// Ders bazında grupla
			var dersSinavTarihleri = mufredatDersleriList.Select(ders => 
			{
				var key = $"{ders.DersAdi}_{ders.Sinif}_{ders.Bolum}";
				var dersProgramiIds = dersAdiToIdsMap.ContainsKey(key) ? dersAdiToIdsMap[key] : new List<int>();
				
				// Bu derslere ait sınav tarihlerini bul
				var vizeTarihi = tumSinavTarihleri.FirstOrDefault(s => 
					dersProgramiIds.Contains(s.DersProgramiId) && s.SinavTipi == "Vize");
				var finalTarihi = tumSinavTarihleri.FirstOrDefault(s => 
					dersProgramiIds.Contains(s.DersProgramiId) && s.SinavTipi == "Final");
				
				return new
				{
					Ders = ders,
					VizeTarihi = vizeTarihi,
					FinalTarihi = finalTarihi
				};
			}).ToList();

			ViewBag.DersSinavTarihleri = dersSinavTarihleri;
			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
			return View();
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SinavTarihiEkle(int dersProgramiId, string sinavTipi, DateTime tarih, string? saat, string? salon, string? aciklama)
		{
			if (sinavTipi != "Vize" && sinavTipi != "Final")
			{
				TempData["Error"] = "Sınav tipi 'Vize' veya 'Final' olmalıdır.";
				return RedirectToAction("SinavTarihleri");
			}

			// Ders programını bul (ID'ye göre)
			var dersProgrami = await _context.DersProgramlari.FindAsync(dersProgramiId);
			if (dersProgrami == null)
			{
				TempData["Error"] = "Ders programı bulunamadı.";
				return RedirectToAction("SinavTarihleri");
			}
			
			// Müfredat kontrolü: Bu ders müfredatta var mı?
			var mufredatDersleri = GetMufredatDersleri();
			if (!mufredatDersleri.ContainsKey(dersProgrami.Sinif) || 
			    !mufredatDersleri[dersProgrami.Sinif].Contains(dersProgrami.DersAdi))
			{
				TempData["Error"] = "Bu ders müfredatta tanımlı değil.";
				return RedirectToAction("SinavTarihleri");
			}

			// Aynı ders ve sınav tipi için mevcut tarihi kontrol et
			var mevcutSinav = await _context.SinavTarihleri
				.FirstOrDefaultAsync(s => s.DersProgramiId == dersProgramiId && s.SinavTipi == sinavTipi);

			if (mevcutSinav != null)
			{
				// Mevcut tarihi güncelle
				mevcutSinav.Tarih = tarih;
				mevcutSinav.Saat = saat;
				mevcutSinav.Salon = salon;
				mevcutSinav.Aciklama = aciklama;
				TempData["Success"] = $"{dersProgrami.DersAdi} dersinin {sinavTipi} tarihi güncellendi.";
			}
			else
			{
				// Yeni tarih ekle
				var yeniSinavTarihi = new SinavTarihi
				{
					DersProgramiId = dersProgramiId,
					SinavTipi = sinavTipi,
					Tarih = tarih,
					Saat = saat,
					Salon = salon,
					Aciklama = aciklama,
					OlusturmaTarihi = DateTime.UtcNow
				};

				_context.SinavTarihleri.Add(yeniSinavTarihi);
				TempData["Success"] = $"{dersProgrami.DersAdi} dersinin {sinavTipi} tarihi eklendi.";
			}

			await _context.SaveChangesAsync();
			return RedirectToAction("SinavTarihleri");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SinavTarihiSil(int id)
		{
			var sinavTarihi = await _context.SinavTarihleri.FindAsync(id);
			if (sinavTarihi != null)
			{
				_context.SinavTarihleri.Remove(sinavTarihi);
				await _context.SaveChangesAsync();
				TempData["Success"] = "Sınav tarihi başarıyla silindi.";
			}
			else
			{
				TempData["Error"] = "Sınav tarihi bulunamadı.";
			}

			return RedirectToAction("SinavTarihleri");
		}

		public async Task<IActionResult> Mufredat()
		{
			// Aktif dönem bilgisini al (sistem tarihine göre)
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();
			
			var mufredat = new Dictionary<string, List<MufredatDersi>>
			{
				["1. Sınıf"] = new List<MufredatDersi>
				{
					// 1. Yarıyıl (Güz) - Toplam: 30 kredi
					new MufredatDersi { DersAdi = "Yabancı Dil I", Kredi = 2 },
					new MufredatDersi { DersAdi = "Matematik I", Kredi = 6 },
					new MufredatDersi { DersAdi = "Fizik I", Kredi = 6 },
					new MufredatDersi { DersAdi = "Kimya", Kredi = 6 },
					new MufredatDersi { DersAdi = "Bilgisayar Mühendisliğine Giriş", Kredi = 2 },
					new MufredatDersi { DersAdi = "Programlamaya Giriş", Kredi = 6 },
					new MufredatDersi { DersAdi = "Bilişim Teknolojilerine Giriş", Kredi = 2 },
					// 2. Yarıyıl (Bahar) - Toplam: 30 kredi
					new MufredatDersi { DersAdi = "Yabancı Dil II", Kredi = 2 },
					new MufredatDersi { DersAdi = "Matematik II", Kredi = 6 },
					new MufredatDersi { DersAdi = "Fizik II", Kredi = 6 },
					new MufredatDersi { DersAdi = "Ayrık Matematik", Kredi = 5 },
					new MufredatDersi { DersAdi = "Lineer Cebir", Kredi = 5 },
					new MufredatDersi { DersAdi = "Nesneye Yönelik Programlama", Kredi = 6 }
				},
				["2. Sınıf"] = new List<MufredatDersi>
				{
					// 3. Yarıyıl (Güz) - Toplam: 30 kredi
					new MufredatDersi { DersAdi = "Türk Dili I", Kredi = 2 },
					new MufredatDersi { DersAdi = "Atatürk İlkeleri ve İnkılap Tarihi I", Kredi = 2 },
					new MufredatDersi { DersAdi = "Diferansiyel Denklemler", Kredi = 5 },
					new MufredatDersi { DersAdi = "Sayısal Tasarım", Kredi = 6 },
					new MufredatDersi { DersAdi = "Veri Yapıları ve Algoritmalar", Kredi = 5 },
					new MufredatDersi { DersAdi = "Görsel Programlama", Kredi = 5 },
					new MufredatDersi { DersAdi = "Programlama Dilleri", Kredi = 5 },
					// 4. Yarıyıl (Bahar) - Toplam: 30 kredi
					new MufredatDersi { DersAdi = "Türk Dili II", Kredi = 2 },
					new MufredatDersi { DersAdi = "Atatürk İlkeleri ve İnkılap Tarihi II", Kredi = 2 },
					new MufredatDersi { DersAdi = "Olasılık ve İstatistik", Kredi = 4 },
					new MufredatDersi { DersAdi = "Bilgisayar Organizasyonu ve Tasarımı", Kredi = 5 },
					new MufredatDersi { DersAdi = "Otomata Teorisi", Kredi = 4 },
					new MufredatDersi { DersAdi = "Web Programlama", Kredi = 4 },
					new MufredatDersi { DersAdi = "Elektronik Devreler", Kredi = 5 },
					new MufredatDersi { DersAdi = "Sinyaller ve Sistemler", Kredi = 4 }
				},
				["3. Sınıf"] = new List<MufredatDersi>
				{
					// 5. Yarıyıl (Güz) - Zorunlu
					new MufredatDersi { DersAdi = "İşletim Sistemleri", Kredi = 5 },
					new MufredatDersi { DersAdi = "Yazılım Mühendisliği", Kredi = 5 },
					new MufredatDersi { DersAdi = "Mikrodenetleyiciler", Kredi = 6 },
					new MufredatDersi { DersAdi = "Veri Tabanı Yönetim Sistemleri", Kredi = 5 },
					// 5. Yarıyıl (Güz) - Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Ders I", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders II", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders III", Kredi = 3 },
					// 6. Yarıyıl (Bahar) - Zorunlu
					new MufredatDersi { DersAdi = "Algoritmaların Tasarımı ve Analizi", Kredi = 5 },
					new MufredatDersi { DersAdi = "Bilgisayar Ağları", Kredi = 6 },
					new MufredatDersi { DersAdi = "Paralel Programlamaya Giriş", Kredi = 5 },
					new MufredatDersi { DersAdi = "Kontrol Sistemleri", Kredi = 5 },
					// 6. Yarıyıl (Bahar) - Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Ders IV", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders V", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders VI", Kredi = 3 }
				},
				["4. Sınıf"] = new List<MufredatDersi>
				{
					// 7. Yarıyıl (Güz) - Zorunlu
					new MufredatDersi { DersAdi = "İş Sağlığı ve Güvenliği I", Kredi = 2 },
					new MufredatDersi { DersAdi = "Seçmeli Tasarım I", Kredi = 5 },
					new MufredatDersi { DersAdi = "Mobil Programlama", Kredi = 6 },
					new MufredatDersi { DersAdi = "Bilgisayar Grafiği", Kredi = 5 },
					new MufredatDersi { DersAdi = "Mühendislik Ekonomisine Giriş", Kredi = 3 },
					// 7. Yarıyıl (Güz) - Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Ders VII", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders VIII", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders IX", Kredi = 3 },
					// 8. Yarıyıl (Bahar) - Zorunlu/Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Tasarım II", Kredi = 6 },
					new MufredatDersi { DersAdi = "Staj", Kredi = 6 },
					new MufredatDersi { DersAdi = "Bilgisayar Müh. Lab", Kredi = 3 },
					new MufredatDersi { DersAdi = "Bilgisayar Müh. Uygulamaları", Kredi = 6 },
					// 8. Yarıyıl (Bahar) - Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Ders X", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders XI", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders XII", Kredi = 3 }
				}
			};

			// Aktif döneme göre filtrele: Sadece aktif dönemdeki dersleri göster
			var filtrelenmisMufredat = new Dictionary<string, List<MufredatDersi>>();
			foreach (var sinifKvp in mufredat)
			{
				var sinif = sinifKvp.Key;
				var sinifNumarasi = ParseSinif(sinif);
				var filtrelenmisDersler = new List<MufredatDersi>();
				
				foreach (var ders in sinifKvp.Value)
				{
					// Dersin müfredattaki dönemini kontrol et
					var mufredatDonem = GetDonemFromDersAdi(ders.DersAdi, sinifNumarasi);
					
					// Sadece aktif dönemdeki dersleri ekle
					if (mufredatDonem == aktifDonem)
					{
						filtrelenmisDersler.Add(ders);
					}
				}
				
				if (filtrelenmisDersler.Any())
				{
					filtrelenmisMufredat[sinif] = filtrelenmisDersler;
				}
			}
			
			ViewBag.Mufredat = filtrelenmisMufredat;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
			ViewBag.AktifYil = aktifYil;
			
			// Seçmeli ders seçeneklerini hazırla (her seçmeli ders için alt dersler)
			var secmeliDersSecenekleri = new Dictionary<string, List<string>>();
			foreach (var sinifKvp in filtrelenmisMufredat)
			{
				var sinif = sinifKvp.Key;
				var sinifNumarasi = ParseSinif(sinif);
				
				// Sadece 3. ve 4. sınıf için seçmeli ders seçenekleri var
				if (sinifNumarasi != 3 && sinifNumarasi != 4)
					continue;
				
				var secmeliDersIsimleri = GetSecmeliDersIsimleri(sinif, aktifDonem);
				if (!secmeliDersIsimleri.Any())
					continue;
				
				// Seçmeli ders numaralarını belirle
				int secmeliDersNumarasi = 0;
				if (sinifNumarasi == 3)
				{
					secmeliDersNumarasi = aktifDonem == 1 ? 1 : 4; // Güz: I, II, III | Bahar: IV, V, VI
				}
				else if (sinifNumarasi == 4)
				{
					secmeliDersNumarasi = aktifDonem == 1 ? 7 : 10; // Güz: VII, VIII, IX | Bahar: X, XI, XII
				}
				
				// Her seçmeli ders grubu için seçenekleri ekle
				for (int i = 0; i < secmeliDersIsimleri.Count; i++)
				{
					var grup = secmeliDersIsimleri[i];
					var secmeliDersAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(secmeliDersNumarasi + i)}";
					secmeliDersSecenekleri[secmeliDersAdi] = grup;
				}
			}
			ViewBag.SecmeliDersSecenekleri = secmeliDersSecenekleri;
			
			// Toplam kredi hesaplama: Her sınıf için toplam kredi (aktif dönemdeki dersler için)
			var toplamKrediler = new Dictionary<string, int>();
			foreach (var entry in filtrelenmisMufredat)
			{
				// Aktif dönemdeki derslerin toplam kredisi
				toplamKrediler[entry.Key] = entry.Value.Sum(d => d.Kredi);
			}
			ViewBag.ToplamKredi = toplamKrediler;

			return View();
		}

		// Kullanıcı Yönetimi
		public async Task<IActionResult> Kullanicilar()
		{
			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();
			
			// Aktif dönemdeki tüm dersleri hazırla (ViewBag'e gönderilecek)
			var mufredatDersleri = GetMufredatDersleri();
			var aktifDonemDersleri = new Dictionary<string, List<string>>();
			
			foreach (var sinifKvp in mufredatDersleri)
			{
				var sinif = sinifKvp.Key;
				var sinifNumarasi = ParseSinif(sinif);
				var sinifDersleri = new List<string>();
				
				foreach (var dersAdi in sinifKvp.Value)
				{
					var dersDonem = GetDonemFromDersAdi(dersAdi, sinifNumarasi);
					if (dersDonem == aktifDonem)
					{
						sinifDersleri.Add(dersAdi);
					}
				}
				
				if (sinifDersleri.Any())
				{
					aktifDonemDersleri[sinif] = sinifDersleri;
				}
			}
			
			ViewBag.AktifDonemDersleri = aktifDonemDersleri;
			
			// Tüm öğrencileri getir
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			var ogrenciList = ogrenciler.OrderBy(o => o.Email).ToList();
			
			// Tüm öğretmenleri getir
			var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
			var ogretmenList = ogretmenler.OrderBy(o => o.Email).ToList();

			// Müfredat panelindeki ders listesini al
			var krediHaritasi = DefaultKrediHaritasi();

			// Öğretmenlerin derslerini getir (sınıf kontrolü yapmadan, sadece öğretmen ID'sine göre)
			var tumOgretmenDersleri = await _context.DersProgramlari
				.Where(d => ogretmenList.Select(o => o.Id).Contains(d.OgretmenId))
				.ToListAsync();

			// Her öğretmen için aktif dönemdeki dersleri filtrele
			var ogretmenDersleri = new List<DersProgrami>();
			
			foreach (var ogretmen in ogretmenList)
			{
				// Bu öğretmenin derslerini al (sınıf kontrolü yapmadan)
				var buOgretmenDersleri = tumOgretmenDersleri
					.Where(d => d.OgretmenId == ogretmen.Id)
					.ToList();
				
				// Aktif dönemdeki dersleri filtrele
				foreach (var ders in buOgretmenDersleri)
				{
					if (ders.Donem == aktifDonem)
					{
						ogretmenDersleri.Add(ders);
					}
				}
			}

			// Öğrenciler için AGNO ve dönem bilgilerini hesapla
			// Ayrıca dönem tekrarı durumunu kontrol et ve güncelle
			var ogrenciAGNOLari = new Dictionary<string, (double GenelAGNO, Dictionary<(int Yil, int Donem), double> DonemAGNOLari)>();
			var ogrenciDonemTekrarDurumlari = new Dictionary<string, bool>();
			
			foreach (var ogrenci in ogrenciList)
			{
				var genelAGNO = CalculateAGNO(ogrenci.Id);
				var donemAGNOLari = CalculateDonemBazindaAGNO(ogrenci.Id);
				ogrenciAGNOLari[ogrenci.Id] = (genelAGNO, donemAGNOLari);
				
				// Dönem tekrarı durumunu kontrol et ve güncelle
				var donemTekrarGerekli = CheckDonemTekrar(ogrenci.Id);
				ogrenciDonemTekrarDurumlari[ogrenci.Id] = donemTekrarGerekli;
				
				// Veritabanında güncelle
				if (ogrenci.DönemTekrarıGerekiyor != donemTekrarGerekli)
				{
					ogrenci.DönemTekrarıGerekiyor = donemTekrarGerekli;
					await _userManager.UpdateAsync(ogrenci);
				}
			}

			ViewBag.Ogrenciler = ogrenciList;
			ViewBag.Ogretmenler = ogretmenList;
			ViewBag.OgretmenDersleri = ogretmenDersleri;
			ViewBag.OgrenciAGNOLari = ogrenciAGNOLari;
			ViewBag.OgrenciDonemTekrarDurumlari = ogrenciDonemTekrarDurumlari;
			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
			
			// Sadece müfredat panelindeki dersleri göster
			var mufredatDersAdlari = mufredatDersleri.Values
				.SelectMany(d => d)
				.Distinct()
				.OrderBy(d => d)
				.ToList();
			ViewBag.Dersler = mufredatDersAdlari;
			
			return View();
		}

		// Tüm öğrencileri 1. sınıfa al ve AGNO'yu temizle
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> TumOgrencileriBirinciSinifYapVeAGNOTemizle()
		{
			try
			{
				var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
				var guncellenenSayisi = 0;
				var silinenKayitSayisi = 0;
				var silinenAGNOSayisi = 0;

				foreach (var ogrenci in ogrenciler)
				{
					// Öğrenci bilgilerini güncelle
					ogrenci.Sinif = "1. Sınıf";
					ogrenci.Ortalama = 0;
					ogrenci.Mezun = false;
					ogrenci.MezuniyetTarihi = null;
					ogrenci.DönemTekrarıGerekiyor = false;
					
					await _userManager.UpdateAsync(ogrenci);
					guncellenenSayisi++;

					// Öğrencinin tüm ders kayıtlarını sil (notlar dahil)
					var ogrenciKayitlari = await _context.OgrenciDersKayitlari
						.Where(k => k.StudentId == ogrenci.Id)
						.ToListAsync();

					if (ogrenciKayitlari.Any())
					{
						_context.OgrenciDersKayitlari.RemoveRange(ogrenciKayitlari);
						silinenKayitSayisi += ogrenciKayitlari.Count;
					}

					// Öğrencinin tüm dönem AGNO kayıtlarını sil
					var ogrenciAGNOLari = await _context.OgrenciDonemAGNOLari
						.Where(a => a.StudentId == ogrenci.Id)
						.ToListAsync();

					if (ogrenciAGNOLari.Any())
					{
						_context.OgrenciDonemAGNOLari.RemoveRange(ogrenciAGNOLari);
						silinenAGNOSayisi += ogrenciAGNOLari.Count;
					}
				}

				await _context.SaveChangesAsync();

				TempData["Success"] = $"Tüm öğrenciler 1. sınıfa alındı ve AGNO'lar temizlendi. {guncellenenSayisi} öğrenci güncellendi, {silinenKayitSayisi} ders kaydı silindi, {silinenAGNOSayisi} AGNO kaydı silindi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"İşlem sırasında bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Kullanicilar");
		}


		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgrenciGuncelle(string userId, string bolum, string sinif, decimal? ortalama)
		{
			if (string.IsNullOrEmpty(userId))
			{
				TempData["Error"] = "Kullanıcı bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			var user = await _userManager.FindByIdAsync(userId);
			if (user == null)
			{
				TempData["Error"] = "Kullanıcı bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			// Bölüm, sınıf ve ortalama güncelle (Bölüm her zaman Bilgisayar Mühendisliği)
			user.Bolum = "Bilgisayar Mühendisliği";
			user.Sinif = sinif;
			user.Ortalama = ortalama;

			var result = await _userManager.UpdateAsync(user);
			if (result.Succeeded)
			{
				TempData["Success"] = $"Öğrenci {user.Email} başarıyla güncellendi.";
			}
			else
			{
				TempData["Error"] = "Güncelleme sırasında bir hata oluştu.";
			}

			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgretmenSinifGuncelle(string userId, string sinif)
		{
			// Bu metod artık kullanılmıyor - öğretmenler belirli bir sınıfa bağlı değil
			// Admin ders seçiyor, sınıf bilgisi ders adından otomatik belirleniyor
			TempData["Error"] = "Bu işlem artık kullanılmamaktadır. Lütfen ders atama işlemini kullanın.";
			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgretmenDersEkle(string ogretmenId, string dersAdi, string bolum)
		{
			if (string.IsNullOrEmpty(ogretmenId) || string.IsNullOrEmpty(dersAdi))
			{
				TempData["Error"] = "Lütfen tüm alanları doldurunuz (Öğretmen, Ders).";
				return RedirectToAction("Kullanicilar");
			}

			// Bölüm her zaman Bilgisayar Mühendisliği
			var sabitBolum = "Bilgisayar Mühendisliği";

			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();
			
			// Dersin hangi sınıfa ait olduğunu belirle (ders adına göre)
			var dersSinifi = GetDersSinifi(dersAdi);
			if (string.IsNullOrEmpty(dersSinifi))
			{
				TempData["Error"] = "Ders sınıfı belirlenemedi. Lütfen geçerli bir ders seçiniz.";
				return RedirectToAction("Kullanicilar");
			}
			
			// Dersin dönemini belirle (ders adına göre)
			var sinifNumarasi = ParseSinif(dersSinifi);
			var dersDonem = GetDonemFromDersAdi(dersAdi, sinifNumarasi);
			
			// Aktif dönemdeki dersleri kontrol et
			if (dersDonem != aktifDonem)
			{
				var donemAdi = aktifDonem == 1 ? "Güz" : "Bahar";
				TempData["Error"] = $"Bu ders aktif dönemde ({donemAdi}) verilmemektedir.";
				return RedirectToAction("Kullanicilar");
			}
			
			// Kredi bilgisini al
			var krediHaritasi = DefaultKrediHaritasi();
			var kredi = 3; // Varsayılan
			if (krediHaritasi.ContainsKey(dersSinifi) && krediHaritasi[dersSinifi].ContainsKey(dersAdi))
			{
				kredi = krediHaritasi[dersSinifi][dersAdi];
			}
			
			var isSecmeli = dersAdi.Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) || 
			                 dersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase);

			// Öğretmenin bu bölüm-ders-dönem kombinasyonuna zaten kayıtlı olup olmadığını kontrol et
			var mevcutDers = await _context.DersProgramlari
				.FirstOrDefaultAsync(d => d.OgretmenId == ogretmenId && 
				                          d.DersAdi == dersAdi && 
				                          d.Bolum == sabitBolum && 
				                          d.Donem == dersDonem);

			if (mevcutDers != null)
			{
				TempData["Error"] = "Bu öğretmen zaten bu derse kayıtlı.";
				return RedirectToAction("Kullanicilar");
			}

			// Yeni ders programı ekle (gün ve saat boş, admin ders programı sayfasından düzenleyebilir)
			var yeniDers = new DersProgrami
			{
				OgretmenId = ogretmenId,
				DersAdi = dersAdi,
				Bolum = sabitBolum,
				Sinif = dersSinifi,
				Donem = dersDonem,
				Kredi = kredi,
				IsSecmeli = isSecmeli,
				Gun = "",
				Saat = "",
				Kontenjan = isSecmeli ? 30 : 0
			};

			_context.DersProgramlari.Add(yeniDers);
			await _context.SaveChangesAsync();

			TempData["Success"] = "Ders başarıyla eklendi. Ders programını (gün ve saat) düzenlemek için Ders Programı Yönetimi sayfasını kullanabilirsiniz.";
			return RedirectToAction("Kullanicilar");
		}
		
		// Ders adına göre hangi sınıfa ait olduğunu belirle
		private string GetDersSinifi(string dersAdi)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return string.Empty;

			var mufredatDersleri = GetMufredatDersleri();
			
			foreach (var sinifKvp in mufredatDersleri)
			{
				if (sinifKvp.Value.Contains(dersAdi))
				{
					return sinifKvp.Key;
				}
			}
			
			return string.Empty;
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> TumOgretmenDersleriniSifirla()
		{
			try
			{
				var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
				var silinenDersSayisi = 0;

				foreach (var ogretmen in ogretmenler)
				{
					// Öğretmenin tüm derslerini sil
					var ogretmenDersleri = await _context.DersProgramlari
						.Where(d => d.OgretmenId == ogretmen.Id)
						.ToListAsync();

					if (ogretmenDersleri.Any())
					{
						_context.DersProgramlari.RemoveRange(ogretmenDersleri);
						silinenDersSayisi += ogretmenDersleri.Count;
					}

					// Öğretmenin sınıf bilgisini temizle
					ogretmen.Sinif = null;
					await _userManager.UpdateAsync(ogretmen);
				}

				await _context.SaveChangesAsync();

				TempData["Success"] = $"{ogretmenler.Count} öğretmenin {silinenDersSayisi} dersi başarıyla silindi. Tüm öğretmenlerin sınıf bilgileri temizlendi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"İşlem sırasında bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgretmenlereVarsayilanSinifAta()
		{
			// Bu metod artık kullanılmıyor - öğretmenler belirli bir sınıfa bağlı değil
			// Admin ders seçiyor, sınıf bilgisi ders adından otomatik belirleniyor
			TempData["Error"] = "Bu işlem artık kullanılmamaktadır. Lütfen ders atama işlemini kullanın.";
			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgretmenDersSil(int dersProgramiId)
		{
			var dersProgrami = await _context.DersProgramlari.FindAsync(dersProgramiId);
			if (dersProgrami != null)
			{
				// Aynı öğretmen ve ders adına sahip tüm kayıtları bul ve sil
				var silinecekDersler = await _context.DersProgramlari
					.Where(d => d.OgretmenId == dersProgrami.OgretmenId && d.DersAdi == dersProgrami.DersAdi)
					.ToListAsync();

				_context.DersProgramlari.RemoveRange(silinecekDersler);
				await _context.SaveChangesAsync();
				TempData["Success"] = "Ders başarıyla silindi.";
			}
			else
			{
				TempData["Error"] = "Ders bulunamadı.";
			}

			return RedirectToAction("Kullanicilar");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> RolDegistir(string userId, string yeniRol)
		{
			if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(yeniRol))
			{
				TempData["Error"] = "Geçersiz işlem.";
				return RedirectToAction("Kullanicilar");
			}

			var user = await _userManager.FindByIdAsync(userId);
			if (user == null)
			{
				TempData["Error"] = "Kullanıcı bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			// Mevcut rolleri al (Admin hariç)
			var mevcutRoller = await _userManager.GetRolesAsync(user);
			foreach (var rol in mevcutRoller)
			{
				if (rol != "Admin")
				{
					await _userManager.RemoveFromRoleAsync(user, rol);
				}
			}

			// Yeni rolü ekle
			if (yeniRol != "Admin")
			{
				await _userManager.AddToRoleAsync(user, yeniRol);
				TempData["Success"] = $"Kullanıcı {user.Email} için rol {yeniRol} olarak değiştirildi.";
			}

			return RedirectToAction("Kullanicilar");
		}

		// Ders Kayıt Zamanı Yönetimi
		public async Task<IActionResult> DersKayitZamani()
		{
			var kayitZamanlari = await _context.DersKayitZamanlari
				.OrderByDescending(d => d.AkademikYil)
				.ThenByDescending(d => d.Donem)
				.ToListAsync();

			// Sistem tarihine göre aktif akademik yılı al
			var (aktifYil, _) = await _sistemTarihiService.GetAktifDonemAsync();

			ViewBag.DersKayitZamanlari = kayitZamanlari;
			ViewBag.AktifAkademikYil = aktifYil;
			return View();
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersKayitZamaniEkle(int akademikYil, int donem, DateTime baslangicTarihi, DateTime bitisTarihi)
		{
			if (donem < 1 || donem > 2)
			{
				TempData["Error"] = "Dönem 1 veya 2 olmalıdır.";
				return RedirectToAction("DersKayitZamani");
			}

			if (bitisTarihi <= baslangicTarihi)
			{
				TempData["Error"] = "Bitiş tarihi başlangıç tarihinden sonra olmalıdır.";
				return RedirectToAction("DersKayitZamani");
			}

			// Aynı dönem için zaten kayıt var mı kontrol et
			var mevcut = await _context.DersKayitZamanlari
				.FirstOrDefaultAsync(d => d.AkademikYil == akademikYil && d.Donem == donem);

			if (mevcut != null)
			{
				TempData["Error"] = "Bu akademik yıl ve dönem için zaten bir kayıt zamanı tanımlıdır.";
				return RedirectToAction("DersKayitZamani");
			}

			var yeniKayitZamani = new DersKayitZamani
			{
				AkademikYil = akademikYil,
				Donem = donem,
				BaslangicTarihi = baslangicTarihi,
				BitisTarihi = bitisTarihi,
				Aktif = false
			};

			_context.DersKayitZamanlari.Add(yeniKayitZamani);
			await _context.SaveChangesAsync();

			TempData["Success"] = "Ders kayıt zamanı başarıyla eklendi.";
			return RedirectToAction("DersKayitZamani");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersKayitZamaniAktiflestir(int id)
		{
			var kayitZamani = await _context.DersKayitZamanlari.FindAsync(id);
			if (kayitZamani == null)
			{
				TempData["Error"] = "Ders kayıt zamanı bulunamadı.";
				return RedirectToAction("DersKayitZamani");
			}

			// Diğer tüm kayıt zamanlarını pasif yap
			var tumKayitZamanlari = await _context.DersKayitZamanlari.ToListAsync();
			foreach (var kz in tumKayitZamanlari)
			{
				kz.Aktif = false;
			}

			// Seçileni aktif yap
			kayitZamani.Aktif = true;
			await _context.SaveChangesAsync();

			TempData["Success"] = "Ders kayıt zamanı aktif edildi.";
			return RedirectToAction("DersKayitZamani");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersKayitZamaniPasiflestir(int id)
		{
			var kayitZamani = await _context.DersKayitZamanlari.FindAsync(id);
			if (kayitZamani == null)
			{
				TempData["Error"] = "Ders kayıt zamanı bulunamadı.";
				return RedirectToAction("DersKayitZamani");
			}

			kayitZamani.Aktif = false;
			await _context.SaveChangesAsync();

			TempData["Success"] = "Ders kayıt zamanı pasif edildi.";
			return RedirectToAction("DersKayitZamani");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersKayitZamaniSil(int id)
		{
			var kayitZamani = await _context.DersKayitZamanlari.FindAsync(id);
			if (kayitZamani == null)
			{
				TempData["Error"] = "Ders kayıt zamanı bulunamadı.";
				return RedirectToAction("DersKayitZamani");
			}

			_context.DersKayitZamanlari.Remove(kayitZamani);
			await _context.SaveChangesAsync();

			TempData["Success"] = "Ders kayıt zamanı başarıyla silindi.";
			return RedirectToAction("DersKayitZamani");
		}

		// 1. ve 2. sınıf derslerini manuel ekle (hızlı erişim için)
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> EkleBirVeIkiSinifDersleri()
		{
			await EnsureBirVeIkiSinifDersleriAsync();
			TempData["Success"] = "1. ve 2. sınıf dersleri kontrol edildi ve eksik olanlar eklendi.";
			return RedirectToAction("DersProgrami");
		}

		// 1. ve 2. sınıf derslerini otomatik ekle (eksik olanları)
		private async Task EnsureBirVeIkiSinifDersleriAsync()
		{
			try
			{
				// Öğretmenleri al
				var teacher1 = await _userManager.FindByEmailAsync("ogretmen@obs.local");   // 1. Sınıf
				var teacher2 = await _userManager.FindByEmailAsync("ogretmen2@obs.local");  // 2. Sınıf

				if (teacher1 == null || teacher2 == null)
				{
					return; // Öğretmenler yoksa sessizce çık
				}

				var eklenenDersSayisi = 0;
				var bolum = "Bilgisayar Mühendisliği";

				// 1. Sınıf dersleri
				var birinciSinifDersleri = new List<(string DersAdi, int Kredi, int Donem)>
				{
					// 1. Yarıyıl (Güz) - Donem = 1
					("Yabancı Dil I", 2, 1),
					("Matematik I", 6, 1),
					("Fizik I", 6, 1),
					("Kimya", 6, 1),
					("Bilgisayar Mühendisliğine Giriş", 2, 1),
					("Programlamaya Giriş", 6, 1),
					("Bilişim Teknolojilerine Giriş", 2, 1),
					// 2. Yarıyıl (Bahar) - Donem = 2
					("Yabancı Dil II", 2, 2),
					("Matematik II", 6, 2),
					("Fizik II", 6, 2),
					("Ayrık Matematik", 5, 2),
					("Lineer Cebir", 5, 2),
					("Nesneye Yönelik Programlama", 6, 2)
				};

				// 2. Sınıf dersleri
				var ikinciSinifDersleri = new List<(string DersAdi, int Kredi, int Donem)>
				{
					// 3. Yarıyıl (Güz) - Donem = 1
					("Türk Dili I", 2, 1),
					("Atatürk İlkeleri ve İnkılap Tarihi I", 2, 1),
					("Diferansiyel Denklemler", 5, 1),
					("Sayısal Tasarım", 6, 1),
					("Veri Yapıları ve Algoritmalar", 5, 1),
					("Görsel Programlama", 5, 1),
					("Programlama Dilleri", 5, 1),
					// 4. Yarıyıl (Bahar) - Donem = 2
					("Türk Dili II", 2, 2),
					("Atatürk İlkeleri ve İnkılap Tarihi II", 2, 2),
					("Olasılık ve İstatistik", 4, 2),
					("Bilgisayar Organizasyonu ve Tasarımı", 5, 2),
					("Otomata Teorisi", 4, 2),
					("Web Programlama", 4, 2),
					("Elektronik Devreler", 5, 2),
					("Sinyaller ve Sistemler", 4, 2)
				};

				// 1. Sınıf derslerini ekle
				foreach (var (dersAdi, kredi, donem) in birinciSinifDersleri)
				{
					// Bu ders zaten var mı kontrol et
					var mevcutDers = await _context.DersProgramlari
						.FirstOrDefaultAsync(d => d.Bolum == bolum && 
						                          d.Sinif == "1. Sınıf" && 
						                          d.DersAdi == dersAdi && 
						                          d.Donem == donem);

					if (mevcutDers == null)
					{
						var yeniDers = new DersProgrami
						{
							Bolum = bolum,
							Sinif = "1. Sınıf",
							Donem = donem,
							DersAdi = dersAdi,
							OgretmenId = teacher1.Id,
							Kredi = kredi,
							IsSecmeli = false,
							Kontenjan = 0, // Zorunlu dersler için kontenjan 0
							Gun = "",
							Saat = ""
						};

						_context.DersProgramlari.Add(yeniDers);
						eklenenDersSayisi++;
					}
				}

				// 2. Sınıf derslerini ekle
				foreach (var (dersAdi, kredi, donem) in ikinciSinifDersleri)
				{
					// Bu ders zaten var mı kontrol et
					var mevcutDers = await _context.DersProgramlari
						.FirstOrDefaultAsync(d => d.Bolum == bolum && 
						                          d.Sinif == "2. Sınıf" && 
						                          d.DersAdi == dersAdi && 
						                          d.Donem == donem);

					if (mevcutDers == null)
					{
						var yeniDers = new DersProgrami
						{
							Bolum = bolum,
							Sinif = "2. Sınıf",
							Donem = donem,
							DersAdi = dersAdi,
							OgretmenId = teacher2.Id,
							Kredi = kredi,
							IsSecmeli = false,
							Kontenjan = 0, // Zorunlu dersler için kontenjan 0
							Gun = "",
							Saat = ""
						};

						_context.DersProgramlari.Add(yeniDers);
						eklenenDersSayisi++;
					}
				}

				if (eklenenDersSayisi > 0)
				{
					await _context.SaveChangesAsync();
				}
			}
			catch (Exception)
			{
				// Hata durumunda sessizce devam et
			}
		}

		// Dummy dersleri veritabanından tamamen sil
		private async Task DeleteDummyDerslerAsync()
		{
			// Tüm dersleri getir
			var tumDerslerDb = await _context.DersProgramlari.ToListAsync();
			
			// Dummy dersleri bul (Ders 1.2, 1.3, 2.1, "1. Sınıf Ders 1-1" gibi)
			var eskiDersler = tumDerslerDb
				.Where(d => d.DersAdi.StartsWith("Ders ") || 
				           (d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) ||
				           Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını da sil
				.ToList();

			if (eskiDersler.Any())
			{
				// Önce bu derslere kayıtlı öğrenci kayıtlarını sil
				var eskiDersIds = eskiDersler.Select(d => d.Id).ToList();
				var eskiKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => eskiDersIds.Contains(k.DersProgramiId))
					.ToListAsync();
				
				if (eskiKayitlar.Any())
				{
					_context.OgrenciDersKayitlari.RemoveRange(eskiKayitlar);
				}
				
				// Dersleri sil
				_context.DersProgramlari.RemoveRange(eskiDersler);
				await _context.SaveChangesAsync();
			}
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

		// AGNO (Ağırlıklı Genel Not Ortalaması) hesaplama
		private double CalculateAGNO(string studentId)
		{
			var tumKayitlar = _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && !string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu != "-" && k.HarfNotu != "M" && k.HarfNotu != "G")
				.ToList();

			if (!tumKayitlar.Any())
			{
				return 0.0;
			}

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
				var enSonKayit = grup
					.OrderByDescending(k => k.AkademikYil)
					.ThenByDescending(k => k.Donem)
					.ThenByDescending(k => k.KayitTarihi)
					.First();

				sonKayitlar.Add(enSonKayit);
			}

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


		// Öğrenci sınıflarını güncelle (yeni akademik yıl başladığında)
		private async Task<bool> OgrenciSiniflariniGuncelleAsync()
		{
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			var guncellenenSayisi = 0;

			foreach (var ogrenci in ogrenciler)
			{
				if (string.IsNullOrWhiteSpace(ogrenci.Sinif))
					continue;

				// Mezun öğrencileri atla
				if (ogrenci.Mezun)
					continue;

				var eskiSinif = ogrenci.Sinif.Trim();
				string? yeniSinif = null;
				bool mezunEt = false;

				switch (eskiSinif)
				{
					case "4. Sınıf":
						// 4. sınıf öğrencileri mezun olur
						mezunEt = true;
						yeniSinif = "Mezun";
						break;
					case "3. Sınıf":
						yeniSinif = "4. Sınıf";
						break;
					case "2. Sınıf":
						yeniSinif = "3. Sınıf";
						break;
					case "1. Sınıf":
						yeniSinif = "2. Sınıf";
						break;
					default:
						// Bilinmeyen sınıf, güncelleme yapma
						continue;
				}

				if (mezunEt)
				{
					ogrenci.Sinif = yeniSinif;
					ogrenci.Mezun = true;
					ogrenci.MezuniyetTarihi = DateTime.UtcNow;
					guncellenenSayisi++;
				}
				else if (!string.IsNullOrEmpty(yeniSinif))
				{
					ogrenci.Sinif = yeniSinif;
					guncellenenSayisi++;
				}
			}

			if (guncellenenSayisi > 0)
			{
				await _context.SaveChangesAsync();
				return true;
			}

			return false;
		}

		// Son 2 dönemin AGNO'sunu kontrol et (MADDE 29: Başarısızlık durumu)
		// En son AGNO ve bir önceki AGNO < 2.00 ise başarısız duruma düşer
		// İki dönem üst üste AGNO 2'nin altında kalırsa:
		// - Aynı sınıfta ise → Sınıf tekrarı (sınıf değişmez)
		// - Farklı sınıflarda ise → Çapraza kalır (sınıf artar ama bir önceki sınıfın FF derslerini vermek zorunda)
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

		// Sistem tarihi ayarlama endpoint'leri
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SistemTarihiAyarla(DateTime tarih, string? aciklama)
		{
			try
			{
				await _sistemTarihiService.SetSistemTarihiAsync(tarih, aciklama);
				
				// Sistem tarihi değiştiğinde öğrenci sınıflarını kontrol et ve güncelle
				await _sistemTarihiService.CheckAndUpdateOgrenciSiniflariAsync();
				
				TempData["Success"] = $"Sistem tarihi {tarih:dd.MM.yyyy} olarak ayarlandı.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Sistem tarihi ayarlanırken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Index");
		}

		// Sistem tarihini gerçek tarihe sıfırla
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SistemTarihiSifirla()
		{
			try
			{
				// Tüm sistem tarihlerini sil
				var mevcutKayitlar = await _context.SistemTarihleri.ToListAsync();
				_context.SistemTarihleri.RemoveRange(mevcutKayitlar);
				await _context.SaveChangesAsync();
				
				TempData["Success"] = "Sistem tarihi gerçek tarihe sıfırlandı.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Sistem tarihi sıfırlanırken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Index");
		}

		// Aktif dönemi getiren helper method (geriye dönük uyumluluk için - artık SistemTarihiService kullanıyor)
		protected async Task<(int AkademikYil, int Donem)> GetAktifDonemAsync()
		{
			return await _sistemTarihiService.GetAktifDonemAsync();
		}

		// TÜM öğrencileri sil (seed data dahil) - Ders kayıtları ve AGNO kayıtları dahil
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> TumOgrencileriSil()
		{
			try
			{
				// TÜM öğrencileri getir (seed data dahil)
				var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
				
				if (!ogrenciler.Any())
				{
					TempData["Success"] = "Silinecek öğrenci bulunamadı.";
					return RedirectToAction("Kullanicilar");
				}

				var ogrenciIds = ogrenciler.Select(o => o.Id).ToList();
				var silinenSayisi = 0;
				var silinenKayitSayisi = 0;
				var silinenAGNOSayisi = 0;

				// 1. Öğrencilerin ders kayıtlarını sil (trigger hatası için direkt SQL kullan)
				var dersKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => ogrenciIds.Contains(k.StudentId))
					.ToListAsync();
				
				if (dersKayitlari.Any())
				{
					silinenKayitSayisi = dersKayitlari.Count;
					// Direkt SQL komutu ile sil (trigger hatası olmaz)
					var ogrenciIdsString = string.Join(",", ogrenciIds.Select(id => $"'{id}'"));
					await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDersKayitlari WHERE StudentId IN ({ogrenciIdsString})");
				}

				// 2. Öğrencilerin dönem AGNO kayıtlarını sil (tablo varsa)
				try
				{
					var agnoKayitlari = await _context.OgrenciDonemAGNOLari
						.Where(a => ogrenciIds.Contains(a.StudentId))
						.ToListAsync();
					
					if (agnoKayitlari.Any())
					{
						silinenAGNOSayisi = agnoKayitlari.Count;
						// Direkt SQL komutu ile sil (trigger hatası olmaz)
						var ogrenciIdsString = string.Join(",", ogrenciIds.Select(id => $"'{id}'"));
						await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDonemAGNOLari WHERE StudentId IN ({ogrenciIdsString})");
					}
				}
				catch (Exception)
				{
					// Tablo yoksa sessizce devam et
				}

				// 3. Öğrenci kullanıcılarını sil (rollerini de kaldır)
				foreach (var ogrenci in ogrenciler)
				{
					// Önce rollerini kaldır
					var ogrenciRolleri = await _userManager.GetRolesAsync(ogrenci);
					if (ogrenciRolleri.Any())
					{
						await _userManager.RemoveFromRolesAsync(ogrenci, ogrenciRolleri);
					}

					// Sonra kullanıcıyı sil
					var result = await _userManager.DeleteAsync(ogrenci);
					if (result.Succeeded)
					{
						silinenSayisi++;
					}
				}

				TempData["Success"] = $"{silinenSayisi} öğrenci (seed data dahil), {silinenKayitSayisi} ders kaydı ve {silinenAGNOSayisi} AGNO kaydı başarıyla silindi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Öğrenciler silinirken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Kullanicilar");
		}

		// Veritabanından TÜM eski seed data öğrencilerini direkt SQL ile temizle (kesin çözüm)
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> VeritabanindanTumEskiOgrencileriTemizle()
		{
			try
			{
				// Direkt SQL ile TÜM Identity tablolarından eski öğrencileri sil
				// Bu, claims, roles, logins, tokens dahil HER ŞEYİ siler
				
				// 1. Önce öğrenci ID'lerini bul (EF Core StringComparison ile StartsWith/EndsWith'i çeviremediği için önce çekip sonra filtreliyoruz)
				var tumKullanicilar = await _context.Users
					.Where(u => u.Email != null)
					.ToListAsync();
				
				var ogrenciler = tumKullanicilar
					.Where(u => u.Email != null && 
					           u.Email.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase) && 
					           u.Email.EndsWith("@obs.local", StringComparison.OrdinalIgnoreCase))
					.Select(u => u.Id)
					.ToList();
				
				if (!ogrenciler.Any())
				{
					TempData["Success"] = "Silinecek eski öğrenci bulunamadı.";
					return RedirectToAction("Kullanicilar");
				}
				
				var ogrenciIdsString = string.Join(",", ogrenciler.Select(id => $"'{id}'"));
				var silinenSayisi = ogrenciler.Count;
				
				// 2. Ders kayıtlarını sil
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDersKayitlari WHERE StudentId IN ({ogrenciIdsString})");
				
				// 3. AGNO kayıtlarını sil
				try
				{
					await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDonemAGNOLari WHERE StudentId IN ({ogrenciIdsString})");
				}
				catch { }
				
				// 4. Identity tablolarından TAMAMEN sil (Türkçe tablo adları)
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM KullaniciTalepleri WHERE UserId IN ({ogrenciIdsString})");
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM KullaniciGirisleri WHERE UserId IN ({ogrenciIdsString})");
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM KullaniciRolleri WHERE UserId IN ({ogrenciIdsString})");
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM KullaniciJetonlari WHERE UserId IN ({ogrenciIdsString})");
				
				// 5. Son olarak kullanıcıları sil
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM Kullanicilar WHERE Id IN ({ogrenciIdsString})");
				
				TempData["Success"] = $"{silinenSayisi} eski öğrenci ve TÜM Identity kayıtları (claims, roles, logins, tokens) veritabanından TAMAMEN silindi. Artık yeni kayıt ile giriş yapabilirsiniz.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Temizleme sırasında bir hata oluştu: {ex.Message}";
			}
			
			return RedirectToAction("Kullanicilar");
		}

		// SeedData'da oluşturulan öğrencileri sil (ogrenci@obs.local ve ogrenci01-40@obs.local)
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SeedOgrencileriSil()
		{
			try
			{
				// SeedData'da oluşturulan öğrenci email pattern'leri
				// Tüm ogrenci*@obs.local formatındaki öğrencileri bul (seed data öğrencileri)
				// UYARI: Bu işlem tüm ogrenci*@obs.local formatındaki öğrencileri silecektir
				// Eğer yeni öğrenciler de aynı email formatını kullanıyorsa, onlar da silinecektir
				// EF Core StringComparison ile StartsWith/EndsWith'i çeviremediği için önce çekip sonra filtreliyoruz
				var tumKullanicilar = await _context.Users
					.Where(u => u.Email != null)
					.ToListAsync();
				
				var seedOgrenciler = tumKullanicilar
					.Where(u => u.Email != null && 
					           u.Email.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase) && 
					           u.Email.EndsWith("@obs.local", StringComparison.OrdinalIgnoreCase))
					.ToList();

				if (!seedOgrenciler.Any())
				{
					TempData["Success"] = "Silinecek SeedData öğrencisi bulunamadı.";
					return RedirectToAction("Kullanicilar");
				}

				var ogrenciIds = seedOgrenciler.Select(o => o.Id).ToList();
				var silinenSayisi = 0;

				// 1. Öğrencilerin ders kayıtlarını sil (trigger hatası için direkt SQL kullan)
				var dersKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => ogrenciIds.Contains(k.StudentId))
					.ToListAsync();
				
				if (dersKayitlari.Any())
				{
					// Direkt SQL komutu ile sil (trigger hatası olmaz)
					var ogrenciIdsString = string.Join(",", ogrenciIds.Select(id => $"'{id}'"));
					await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDersKayitlari WHERE StudentId IN ({ogrenciIdsString})");
				}

				// 2. Öğrencilerin dönem AGNO kayıtlarını sil (tablo varsa)
				try
				{
					var agnoKayitlari = await _context.OgrenciDonemAGNOLari
						.Where(a => ogrenciIds.Contains(a.StudentId))
						.ToListAsync();
					
					if (agnoKayitlari.Any())
					{
						// Direkt SQL komutu ile sil (trigger hatası olmaz)
						var ogrenciIdsString = string.Join(",", ogrenciIds.Select(id => $"'{id}'"));
						await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDonemAGNOLari WHERE StudentId IN ({ogrenciIdsString})");
					}
				}
				catch (Exception)
				{
					// Tablo yoksa sessizce devam et
				}

				// 3. Öğrenci kullanıcılarını sil
				foreach (var ogrenci in seedOgrenciler)
				{
					// Önce öğrencinin tüm rollerini kaldır
					var ogrenciRolleri = await _userManager.GetRolesAsync(ogrenci);
					if (ogrenciRolleri.Any())
					{
						await _userManager.RemoveFromRolesAsync(ogrenci, ogrenciRolleri);
					}

					// Sonra kullanıcıyı sil
					var result = await _userManager.DeleteAsync(ogrenci);
					if (result.Succeeded)
					{
						silinenSayisi++;
					}
					else
					{
						// Hata varsa logla
						var hatalar = string.Join(", ", result.Errors.Select(e => e.Description));
						TempData["Error"] = $"Öğrenci {ogrenci.Email} silinirken hata: {hatalar}";
					}
				}

				TempData["Success"] = $"{silinenSayisi} SeedData öğrencisi ve tüm kayıtları başarıyla silindi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"SeedData öğrencileri silinirken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Kullanicilar");
		}


		// Tek bir öğrenciyi sistemden tamamen sil
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgrenciSil(string userId)
		{
			try
			{
				if (string.IsNullOrEmpty(userId))
				{
					TempData["Error"] = "Öğrenci bulunamadı.";
					return RedirectToAction("Kullanicilar");
				}

				var ogrenci = await _userManager.FindByIdAsync(userId);
				if (ogrenci == null)
				{
					TempData["Error"] = "Öğrenci bulunamadı.";
					return RedirectToAction("Kullanicilar");
				}

				// Öğrenci rolünde mi kontrol et
				var isOgrenci = await _userManager.IsInRoleAsync(ogrenci, "Ogrenci");
				if (!isOgrenci)
				{
					TempData["Error"] = "Bu kullanıcı öğrenci değil.";
					return RedirectToAction("Kullanicilar");
				}

				var ogrenciEmail = ogrenci.Email;

				// 1. Öğrencinin ders kayıtlarını sil
				var dersKayitlari = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == userId)
					.ToListAsync();
				
				if (dersKayitlari.Any())
				{
					_context.OgrenciDersKayitlari.RemoveRange(dersKayitlari);
					await _context.SaveChangesAsync();
				}

				// 2. Öğrencinin dönem AGNO kayıtlarını sil (tablo varsa)
				try
				{
					var agnoKayitlari = await _context.OgrenciDonemAGNOLari
						.Where(a => a.StudentId == userId)
						.ToListAsync();
					
					if (agnoKayitlari.Any())
					{
						_context.OgrenciDonemAGNOLari.RemoveRange(agnoKayitlari);
						await _context.SaveChangesAsync();
					}
				}
				catch (Exception)
				{
					// Tablo yoksa sessizce devam et
				}

				// 3. Öğrencinin rollerini kaldır
				var ogrenciRolleri = await _userManager.GetRolesAsync(ogrenci);
				if (ogrenciRolleri.Any())
				{
					await _userManager.RemoveFromRolesAsync(ogrenci, ogrenciRolleri);
				}

				// 4. Öğrenci kullanıcısını sil
				var result = await _userManager.DeleteAsync(ogrenci);
				if (result.Succeeded)
				{
					TempData["Success"] = $"Öğrenci {ogrenciEmail} ve tüm kayıtları başarıyla silindi.";
				}
				else
				{
					var hatalar = string.Join(", ", result.Errors.Select(e => e.Description));
					TempData["Error"] = $"Öğrenci silinirken bir hata oluştu: {hatalar}";
				}
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Öğrenci silinirken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Kullanicilar");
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

		// Email ile öğrenci sil (eski kayıtları temizlemek için - özellikle ogrenci1 gibi çakışan kayıtlar için)
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgrenciEmailIleSil(string email)
		{
			try
			{
				if (string.IsNullOrEmpty(email))
				{
					TempData["Error"] = "Email adresi gereklidir.";
					return RedirectToAction("Kullanicilar");
				}

				// Hem normalize edilmiş hem de normalize edilmemiş versiyonları bul ve sil
				var normalizedEmail = NormalizeOgrenciEmail(email);
				var silinenSayisi = 0;
				var silinenEmailler = new List<string>();

				// 1. Normalize edilmiş email ile bul
				var ogrenci1 = await _userManager.FindByEmailAsync(normalizedEmail);
				if (ogrenci1 != null)
				{
					await SilOgrenciTamamenAsync(ogrenci1);
					silinenSayisi++;
					silinenEmailler.Add(ogrenci1.Email ?? normalizedEmail);
				}

				// 2. Orijinal email ile bul (normalize edilmemiş versiyon)
				if (email != normalizedEmail)
				{
					var ogrenci2 = await _userManager.FindByEmailAsync(email);
					if (ogrenci2 != null && ogrenci2.Id != ogrenci1?.Id)
					{
						await SilOgrenciTamamenAsync(ogrenci2);
						silinenSayisi++;
						silinenEmailler.Add(ogrenci2.Email ?? email);
					}
				}

				if (silinenSayisi == 0)
				{
					TempData["Error"] = $"Email adresi '{email}' veya normalize edilmiş versiyonu ile öğrenci bulunamadı.";
					return RedirectToAction("Kullanicilar");
				}

				TempData["Success"] = $"{silinenSayisi} öğrenci kaydı ({string.Join(", ", silinenEmailler)}) başarıyla silindi. Artık yeni kayıt ile giriş yapabilirsiniz.";
				return RedirectToAction("Kullanicilar");
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Öğrenci silinirken bir hata oluştu: {ex.Message}";
				return RedirectToAction("Kullanicilar");
			}
		}

		// Öğrenciyi tamamen sil (yardımcı metod) - Identity'den TAMAMEN siler
		private async Task SilOgrenciTamamenAsync(ApplicationUser ogrenci)
		{
			var ogrenciId = ogrenci.Id;

			// 1. Öğrencinin ders kayıtlarını sil (trigger hatası için direkt SQL kullan)
			await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDersKayitlari WHERE StudentId = '{ogrenciId}'");

			// 2. Öğrencinin dönem AGNO kayıtlarını sil (tablo varsa)
			try
			{
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDonemAGNOLari WHERE StudentId = '{ogrenciId}'");
			}
			catch (Exception)
			{
				// Tablo yoksa sessizce devam et
			}

			// 3. Öğrencinin TÜM claims'lerini sil (Identity'den tamamen temizlemek için)
			var claims = await _userManager.GetClaimsAsync(ogrenci);
			foreach (var claim in claims)
			{
				await _userManager.RemoveClaimAsync(ogrenci, claim);
			}

			// 4. Öğrencinin TÜM rollerini kaldır
			var ogrenciRolleri = await _userManager.GetRolesAsync(ogrenci);
			if (ogrenciRolleri.Any())
			{
				await _userManager.RemoveFromRolesAsync(ogrenci, ogrenciRolleri);
			}

			// 5. Öğrencinin TÜM login'lerini sil
			var logins = await _userManager.GetLoginsAsync(ogrenci);
			foreach (var login in logins)
			{
				await _userManager.RemoveLoginAsync(ogrenci, login.LoginProvider, login.ProviderKey);
			}

			// 6. Öğrencinin TÜM token'larını sil
			await _userManager.RemoveAuthenticationTokenAsync(ogrenci, "", "");
			
			// 7. Son olarak kullanıcıyı Identity'den TAMAMEN sil
			await _userManager.DeleteAsync(ogrenci);
		}


		// Seçmeli ders kontenjanını güncelle
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> KontenjanGuncelle(int dersProgramiId, int kontenjan)
		{
			if (kontenjan < 1 || kontenjan > 200)
			{
				TempData["Error"] = "Kontenjan 1-200 arasında olmalıdır.";
				return RedirectToAction("Index");
			}

			var dersProgrami = await _context.DersProgramlari.FindAsync(dersProgramiId);
			if (dersProgrami == null)
			{
				TempData["Error"] = "Ders programı bulunamadı.";
				return RedirectToAction("Index");
			}

			if (!dersProgrami.IsSecmeli)
			{
				TempData["Error"] = "Sadece seçmeli derslerin kontenjanı düzenlenebilir.";
				return RedirectToAction("Index");
			}

			dersProgrami.Kontenjan = kontenjan;
			await _context.SaveChangesAsync();

			TempData["Success"] = $"{dersProgrami.DersAdi} dersinin kontenjanı {kontenjan} olarak güncellendi.";
			return RedirectToAction("Index");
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
		// "I" ile biten dersler Güz (Donem=1), "II" ile biten dersler Bahar (Donem=2)
		// Diğer dersler için ders adına göre mapping
		private int GetDonemFromDersAdi(string dersAdi, int sinifNumarasi = 0, int dersIndex = -1)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return 1; // Varsayılan Güz

			var dersAdiTrimmed = dersAdi.Trim();

			// ÖNEMLİ: "Otomata Teorisi" kesinlikle sadece Bahar döneminde olmalı
			// Bu kontrol en başta yapılmalı, diğer kontrollerden önce
			if (dersAdiTrimmed.Equals("Otomata Teorisi", StringComparison.OrdinalIgnoreCase))
			{
				return 2; // Sadece Bahar dönemi
			}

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
			// 4. sınıf: İlk 8 ders Güz (7. Yarıyıl - indeks 0-7), son 7 ders Bahar (8. Yarıyıl - indeks 8-14)
			if (sinifNumarasi == 4 && dersIndex >= 0)
			{
				return dersIndex < 8 ? 1 : 2; // İlk 8 ders Güz, son 7 ders Bahar
			}

			// Varsayılan: Güz dönemi
			return 1;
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

		// Sınıfa göre öğretmen email'ini belirle
		private string GetOgretmenEmailBySinif(string sinif)
		{
			if (string.IsNullOrWhiteSpace(sinif))
				return string.Empty;

			return sinif switch
			{
				"1. Sınıf" => "ogretmen@obs.local",
				"2. Sınıf" => "ogretmen2@obs.local",
				"3. Sınıf" => "ogretmen3@obs.local",
				"4. Sınıf" => "ogretmen4@obs.local",
				_ => string.Empty
			};
		}

		// Seçmeli ders adından dönem numarasını çıkar (I, II, III, IV, V, VI, VII vs 1, 2, 3, 4, 5, 6, 7)
		private int ExtractDonemNumarasi(string dersAdi)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return 0;

			var dersAdiTrimmed = dersAdi.Trim();

			// Romen rakamları kontrol et (büyükten küçüğe)
			if (dersAdiTrimmed.Contains(" VII", StringComparison.OrdinalIgnoreCase))
				return 7;
			if (dersAdiTrimmed.Contains(" VI", StringComparison.OrdinalIgnoreCase))
				return 6;
			if (dersAdiTrimmed.Contains(" V", StringComparison.OrdinalIgnoreCase))
				return 5;
			if (dersAdiTrimmed.Contains(" IV", StringComparison.OrdinalIgnoreCase))
				return 4;
			if (dersAdiTrimmed.Contains(" III", StringComparison.OrdinalIgnoreCase))
				return 3;
			if (dersAdiTrimmed.Contains(" II", StringComparison.OrdinalIgnoreCase))
				return 2;
			if (dersAdiTrimmed.Contains(" I", StringComparison.OrdinalIgnoreCase))
				return 1;

			// Arap rakamları kontrol et
			for (int i = 1; i <= 7; i++)
			{
				if (dersAdiTrimmed.Contains($" {i}", StringComparison.OrdinalIgnoreCase) ||
				    dersAdiTrimmed.EndsWith($"{i}", StringComparison.OrdinalIgnoreCase))
					return i;
			}

			return 0;
		}

		// Tüm öğrenciler için AGNO'yu hesapla ve güncelle
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> TumOgrencilerAGNOGuncelle()
		{
			try
			{
				var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
				var guncellenenSayisi = 0;

				foreach (var ogrenci in ogrenciler)
				{
					var agno = CalculateAGNO(ogrenci.Id);
					ogrenci.Ortalama = (decimal)agno;
					await _userManager.UpdateAsync(ogrenci);
					guncellenenSayisi++;
				}

				TempData["Success"] = $"{guncellenenSayisi} öğrencinin AGNO'su başarıyla güncellendi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"AGNO güncelleme sırasında bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Kullanicilar");
		}

		// SecmeliGrupId sütununu veritabanına ekle (migration manuel çalıştırma)
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SecmeliGrupIdSutunuEkle()
		{
			try
			{
				// Önce sütunun var olup olmadığını kontrol et
				var sutunVarMi = await _context.Database.ExecuteSqlRawAsync(@"
					IF NOT EXISTS (
						SELECT * FROM INFORMATION_SCHEMA.COLUMNS 
						WHERE TABLE_NAME = 'DersProgramlari' 
						AND COLUMN_NAME = 'SecmeliGrupId'
					)
					BEGIN
						ALTER TABLE DersProgramlari ADD SecmeliGrupId INT NULL;
					END
				");

				// Migration geçmişine ekle
				var migrationId = "20251212120000_AddSecmeliGrupIdToDersProgrami";
				var productVersion = "8.0.16";
				
				await _context.Database.ExecuteSqlRawAsync($@"
					IF NOT EXISTS (
						SELECT * FROM __EFMigrationsHistory 
						WHERE MigrationId = '{migrationId}'
					)
					BEGIN
						INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion)
						VALUES ('{migrationId}', '{productVersion}');
					END
				");

				TempData["Success"] = "SecmeliGrupId sütunu başarıyla veritabanına eklendi.";
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"SecmeliGrupId sütunu eklenirken bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("DersProgrami");
		}

		// Belirli bir sınıf ve dönem için sınıf mevcudunu hesapla
		private async Task<int> GetSinifMevcuduAsync(string sinif, int donem, int akademikYil)
		{
			// O sınıftaki ve o dönemde aktif olan öğrencileri say
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			var mevcut = ogrenciler
				.Where(o => o.Sinif == sinif && o.IsApproved)
				.Count();

			return mevcut;
		}

		// Seçmeli derslerin var olup olmadığını kontrol et ve eksik olanları oluştur
		public async Task EnsureSecmeliDerslerAsync(int aktifYil, int aktifDonem)
		{
			try
			{
				// 3. ve 4. sınıf için seçmeli dersleri kontrol et
				foreach (var sinif in new[] { "3. Sınıf", "4. Sınıf" })
				{
					// Tanımlı seçmeli ders isimlerini al
					var secmeliDersIsimleri = GetSecmeliDersIsimleri(sinif, aktifDonem);
					if (!secmeliDersIsimleri.Any())
						continue;

					var tanimliSecmeliDersIsimleri = secmeliDersIsimleri
						.SelectMany(g => g)
						.ToHashSet(StringComparer.OrdinalIgnoreCase);

					// Mevcut seçmeli dersleri kontrol et
					var mevcutSecmeliDersler = await _context.DersProgramlari
						.Where(d => d.Sinif == sinif && d.Donem == aktifDonem && d.IsSecmeli &&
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
						var sinifMevcudu = await GetSinifMevcuduAsync(sinif, aktifDonem, aktifYil);
						
						// Öğrenci yoksa kontenjan 0 (belirlenmedi)
						int dersBasiKota = sinifMevcudu > 0 
							? (int)Math.Ceiling(sinifMevcudu / 6.0) 
							: 0;

						// Öğretmen kontrolü
						var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
						if (!ogretmenler.Any())
							continue; // Öğretmen yoksa atla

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
									Donem = aktifDonem,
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
			}
			catch (Exception)
			{
				// Hata olsa bile devam et, uygulama çalışmaya devam etsin
			}
		}

		// Seçmeli dersleri oluştur ve kotayı hesapla
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SecmeliDersleriOlustur(string sinif, int donem)
		{
			try
			{
				if (sinif != "3. Sınıf" && sinif != "4. Sınıf")
				{
					TempData["Error"] = "Seçmeli dersler sadece 3. ve 4. sınıflar için oluşturulabilir.";
					return RedirectToAction("DersProgrami");
				}

				// Aktif dönem bilgisini al
				var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();

				// Sınıf mevcudunu hesapla
				var sinifMevcudu = await GetSinifMevcuduAsync(sinif, donem, aktifYil);

				// Öğrenci yoksa kontenjan 0 (belirlenmedi)
				// Öğrenci varsa sınıf mevcuduna göre hesapla
				int dersBasiKota;
				if (sinifMevcudu == 0)
				{
					// Öğrenci yoksa kontenjan belirlenmedi (0)
					dersBasiKota = 0;
				}
				else
				{
					// Kota hesapla: Her grup için 2 ders var, toplam 6 ders
					// Her ders için kota = sınıf mevcudu / 6 (yaklaşık %16.67)
					dersBasiKota = (int)Math.Ceiling(sinifMevcudu / 6.0);
					var toplamKota = dersBasiKota * 6;
					// Eğer toplam kota sınıf mevcudundan fazlaysa, fazlalığı son derse ekle
					var fark = toplamKota - sinifMevcudu;
					if (fark > 0)
					{
						dersBasiKota = (int)Math.Floor(sinifMevcudu / 6.0);
					}
				}

				// Seçmeli ders isimlerini belirle (sınıf ve döneme göre)
				var secmeliDersIsimleri = GetSecmeliDersIsimleri(sinif, donem);
				
				// Tanımlı seçmeli ders isimlerini topla (flat list)
				var tanimliSecmeliDersIsimleri = secmeliDersIsimleri
					.SelectMany(g => g)
					.ToHashSet(StringComparer.OrdinalIgnoreCase);

				// Mevcut seçmeli dersleri kontrol et
				var mevcutSecmeliDersler = await _context.DersProgramlari
					.Where(d => d.Sinif == sinif && d.Donem == donem && d.IsSecmeli)
					.ToListAsync();

				// Kullanılmayan seçmeli dersleri kaldır (tanımlı olmayanlar)
				var kullanilmayanSecmeliDersler = mevcutSecmeliDersler
					.Where(d => !tanimliSecmeliDersIsimleri.Contains(d.DersAdi))
					.ToList();
				
				// Kullanılmayan seçmeli derslere kayıtlı öğrenci var mı kontrol et
				foreach (var kullanilmayanDers in kullanilmayanSecmeliDersler)
				{
					var kayitliOgrenciler = await _context.OgrenciDersKayitlari
						.Where(k => k.DersProgramiId == kullanilmayanDers.Id)
						.AnyAsync();
					
					if (!kayitliOgrenciler)
					{
						// Kayıtlı öğrenci yoksa sil
						_context.DersProgramlari.Remove(kullanilmayanDers);
					}
				}
				
				// Kalan mevcut seçmeli dersleri al (tanımlı olanlar)
				var gecerliSecmeliDersler = mevcutSecmeliDersler
					.Where(d => tanimliSecmeliDersIsimleri.Contains(d.DersAdi))
					.ToList();

				// Eğer zaten seçmeli dersler varsa, güncelle
				if (gecerliSecmeliDersler.Any())
				{
					// Mevcut seçmeli dersleri grupla (sadece tanımlı olanlar)
					var gruplar = gecerliSecmeliDersler
						.Where(d => d.SecmeliGrupId.HasValue)
						.GroupBy(d => d.SecmeliGrupId.Value)
						.ToList();
					
					// Eksik grupları ve dersleri kontrol et ve ekle
					for (int grupIndex = 0; grupIndex < secmeliDersIsimleri.Count; grupIndex++)
					{
						var grupId = grupIndex + 1;
						var dersIsimleri = secmeliDersIsimleri[grupIndex];
						var mevcutGrup = gruplar.FirstOrDefault(g => g.Key == grupId);
						
						if (mevcutGrup == null || mevcutGrup.Count() < 2)
						{
							// Grup eksik veya tam değil, yeni dersler ekle
							var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
							if (!ogretmenler.Any())
							{
								TempData["Error"] = "Seçmeli ders oluşturmak için en az bir öğretmen gereklidir.";
								return RedirectToAction("DersProgrami");
							}
							var varsayilanOgretmen = ogretmenler.First();
							
							// Eksik dersleri ekle
							foreach (var dersAdi in dersIsimleri)
							{
								var mevcutDers = gecerliSecmeliDersler.FirstOrDefault(d => d.DersAdi == dersAdi && d.SecmeliGrupId == grupId);
								if (mevcutDers == null)
								{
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
						}
					}
					
					// Grupları yeniden al (yeni eklenenlerle birlikte)
					await _context.SaveChangesAsync();
					gecerliSecmeliDersler = await _context.DersProgramlari
						.Where(d => d.Sinif == sinif && d.Donem == donem && d.IsSecmeli && 
						           tanimliSecmeliDersIsimleri.Contains(d.DersAdi))
						.ToListAsync();
					
					gruplar = gecerliSecmeliDersler
						.Where(d => d.SecmeliGrupId.HasValue)
						.GroupBy(d => d.SecmeliGrupId.Value)
						.ToList();

					// Her grup için kotayı güncelle
					foreach (var grup in gruplar.OrderBy(g => g.Key))
					{
						var grupDersleri = grup.ToList();
						if (grupDersleri.Count == 2)
						{
							// Her ders için aynı kotayı ata
							grupDersleri[0].Kontenjan = dersBasiKota;
							grupDersleri[1].Kontenjan = dersBasiKota;
						}
					}
					
					// Toplam kota kontrolü: Eğer toplam kota sınıf mevcudundan azsa, son derse ekle (sadece öğrenci varsa)
					if (sinifMevcudu > 0)
					{
						var toplamAtananKota = gruplar.Sum(g => g.Count() * dersBasiKota);
						if (toplamAtananKota < sinifMevcudu && gruplar.Any())
						{
							var sonGrup = gruplar.OrderBy(g => g.Key).Last();
							var sonGrupDersleri = sonGrup.ToList();
							if (sonGrupDersleri.Count >= 2)
							{
								var eksikKota = sinifMevcudu - toplamAtananKota;
								sonGrupDersleri[1].Kontenjan += eksikKota;
							}
						}
					}

					await _context.SaveChangesAsync();
					TempData["Success"] = $"{sinif} {donem}. dönem seçmeli derslerinin kontenjanları güncellendi. (Sınıf Mevcudu: {sinifMevcudu}, Ders Başına Kota: {dersBasiKota})";
				}
				else
				{
					// Yeni seçmeli dersler oluştur
					var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
					if (!ogretmenler.Any())
					{
						TempData["Error"] = "Seçmeli ders oluşturmak için en az bir öğretmen gereklidir.";
						return RedirectToAction("DersProgrami");
					}

					var varsayilanOgretmen = ogretmenler.First();

					// Her seçmeli ders grubu için iki ders oluştur
					var toplamDersSayisi = secmeliDersIsimleri.Count * 2; // 3 grup * 2 ders = 6 ders
					
					for (int grupIndex = 0; grupIndex < secmeliDersIsimleri.Count; grupIndex++)
					{
						var grupId = grupIndex + 1;
						var dersIsimleri = secmeliDersIsimleri[grupIndex];

						// İlk seçmeli ders
						var ders1Kota = dersBasiKota;
						var ders2Kota = dersBasiKota;
						
						// Son grup ve son ders ise, kalan kotayı ekle (sadece öğrenci varsa)
						if (grupIndex == secmeliDersIsimleri.Count - 1 && sinifMevcudu > 0)
						{
							// Toplam atanan kota = (toplam ders sayısı - 1) * ders başına kota
							var toplamAtananKota = (toplamDersSayisi - 1) * dersBasiKota;
							var kalanKota = sinifMevcudu - toplamAtananKota;
							if (kalanKota > 0)
							{
								ders2Kota += kalanKota;
							}
						}

						var ders1 = new DersProgrami
						{
							Bolum = "Bilgisayar Mühendisliği",
							Sinif = sinif,
							Donem = donem,
							DersAdi = dersIsimleri[0],
							OgretmenId = varsayilanOgretmen.Id,
							Kredi = 3,
							IsSecmeli = true,
							Kontenjan = ders1Kota,
							SecmeliGrupId = grupId,
							Gun = "",
							Saat = ""
						};

						var ders2 = new DersProgrami
						{
							Bolum = "Bilgisayar Mühendisliği",
							Sinif = sinif,
							Donem = donem,
							DersAdi = dersIsimleri[1],
							OgretmenId = varsayilanOgretmen.Id,
							Kredi = 3,
							IsSecmeli = true,
							Kontenjan = ders2Kota,
							SecmeliGrupId = grupId,
							Gun = "",
							Saat = ""
						};

						_context.DersProgramlari.Add(ders1);
						_context.DersProgramlari.Add(ders2);
					}

					await _context.SaveChangesAsync();
					var mevcutBilgisi = sinifMevcudu > 0 
						? $"Sınıf Mevcudu: {sinifMevcudu}, Ders Başına Kota: {dersBasiKota}" 
						: "Öğrenci yok (kontenjan belirlenmedi)";
					TempData["Success"] = $"{sinif} {donem}. dönem için seçmeli dersler oluşturuldu. ({mevcutBilgisi}, Toplam Grup: {secmeliDersIsimleri.Count})";
				}

				return RedirectToAction("DersProgrami");
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"Seçmeli dersler oluşturulurken bir hata oluştu: {ex.Message}";
				return RedirectToAction("DersProgrami");
			}
		}

		// Seçmeli ders numarasını Roma rakamına çevir
		private string GetSecmeliDersRomaNumarasi(int numara)
		{
			return numara switch
			{
				1 => "I",
				2 => "II",
				3 => "III",
				4 => "IV",
				5 => "V",
				6 => "VI",
				7 => "VII",
				8 => "VIII",
				9 => "IX",
				10 => "X",
				11 => "XI",
				12 => "XII",
				_ => numara.ToString()
			};
		}

		// Sınıf ve döneme göre seçmeli ders isimlerini döndür (Her dönem 3 grup, her grupta 2 ders)
		private List<List<string>> GetSecmeliDersIsimleri(string sinif, int donem)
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

