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

namespace Obs.Controllers
{
	[Authorize(Roles = "Admin")]
	public class AdminController : Controller
	{
		private readonly UserManager<ApplicationUser> _userManager;
		private readonly ApplicationDbContext _context;

		public AdminController(UserManager<ApplicationUser> userManager, ApplicationDbContext context)
		{
			_userManager = userManager;
			_context = context;
		}

		public async Task<IActionResult> Index()
		{
			// Dummy dersleri sil (her zaman çalışsın)
			await DeleteDummyDerslerAsync();

			// Onay bekleyen kullanıcıları getir (IsApproved = false olanlar)
			// Yeni kayıt olan tüm kullanıcılar buraya düşecek
			var pendingUsers = await _context.Users
				.Where(u => u.IsApproved == false)
				.OrderByDescending(u => u.Id)
				.ToListAsync();

			ViewBag.PendingUsers = pendingUsers;
			return View();
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> ApproveUser(string userId, string role)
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

			// Sadece müfredat panelindeki dersleri filtrele
			var dersProgramlari = tumDersler
				.Where(d => mufredatDersleri.ContainsKey(d.Sinif) && 
				           mufredatDersleri[d.Sinif].Contains(d.DersAdi))
				.ToList();

			// Öğretmenleri getir
			var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
			ViewBag.Ogretmenler = ogretmenler;

			ViewBag.DersProgramlari = dersProgramlari;
			return View();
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

			// Seçmeli ders kontrolü: Sadece 3. ve 4. sınıflar için seçmeli ders olabilir
			if (model.IsSecmeli && (model.Sinif == "1. Sınıf" || model.Sinif == "2. Sınıf"))
			{
				ModelState.AddModelError(nameof(model.IsSecmeli), "Seçmeli dersler sadece 3. ve 4. sınıflar için tanımlanabilir.");
				model.IsSecmeli = false; // Zorla false yap
			}

			if (model.Kontenjan <= 0)
			{
				model.Kontenjan = 30;
			}

			if (model.Kredi <= 0)
			{
				model.Kredi = GetDefaultKredi(model.Sinif, model.DersAdi);
			}

			if (string.IsNullOrWhiteSpace(model.Bolum))
			{
				model.Bolum = "Bilgisayar Mühendisliği";
			}

			if (ModelState.IsValid)
			{
				_context.DersProgramlari.Add(model);
				await _context.SaveChangesAsync();
				TempData["Success"] = "Ders programı başarıyla eklendi.";
			}
			else
			{
				TempData["Error"] = "Lütfen tüm alanları doğru şekilde doldurun.";
			}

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
					["Matematik I"] = 6,
					["Fizik I"] = 5,
					["Kimya"] = 3,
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
					["Atatürk İlkeleri ve İnkılap Tarihi II"] = 2,
					["Lineer Cebir"] = 3
				},
				["3. Sınıf"] = new Dictionary<string, int>
				{
					["Veritabanı Sistemleri"] = 4,
					["Yazılım Mühendisliği"] = 4,
					["Bilgisayar Ağları"] = 4,
					["İşletim Sistemleri"] = 4,
					["Web Programlama"] = 3,
					["Mobil Programlama"] = 3,
					["Bilgisayar Grafikleri"] = 4,
					["Ayrık Matematik"] = 4
				},
				["4. Sınıf"] = new Dictionary<string, int>
				{
					["Bitirme Projesi"] = 6,
					["Yazılım Proje Yönetimi"] = 4,
					["Güvenlik ve Kriptografi"] = 4,
					["Makine Öğrenmesi"] = 4,
					["İnsan Bilgisayar Etkileşimi"] = 3,
					["Yapay Zeka"] = 4,
					["Dağıtık Sistemler"] = 3,
					["Staj"] = 2
				}
			};
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DersProgramiSil(int id)
		{
			var dersProgrami = await _context.DersProgramlari.FindAsync(id);
			if (dersProgrami != null)
			{
				_context.DersProgramlari.Remove(dersProgrami);
				await _context.SaveChangesAsync();
				TempData["Success"] = "Ders programı başarıyla silindi.";
			}
			else
			{
				TempData["Error"] = "Ders programı bulunamadı.";
			}

			return RedirectToAction("DersProgrami");
		}

		public IActionResult Mufredat()
		{
			var mufredat = new Dictionary<string, List<MufredatDersi>>
			{
				["1. Sınıf"] = new List<MufredatDersi>
				{
					new MufredatDersi { DersAdi = "Matematik I", Kredi = 6 },
					new MufredatDersi { DersAdi = "Fizik I", Kredi = 5 },
					new MufredatDersi { DersAdi = "Bilgisayar Bilimlerine Giriş", Kredi = 4 },
					new MufredatDersi { DersAdi = "Programlamaya Giriş", Kredi = 5 },
					new MufredatDersi { DersAdi = "Türk Dili I", Kredi = 2 },
					new MufredatDersi { DersAdi = "İngilizce I", Kredi = 2 },
					new MufredatDersi { DersAdi = "Atatürk İlkeleri ve İnkılap Tarihi I", Kredi = 2 },
					new MufredatDersi { DersAdi = "Temel Elektronik", Kredi = 4 }
				},
				["2. Sınıf"] = new List<MufredatDersi>
				{
					new MufredatDersi { DersAdi = "Matematik II", Kredi = 6 },
					new MufredatDersi { DersAdi = "Fizik II", Kredi = 5 },
					new MufredatDersi { DersAdi = "Veri Yapıları", Kredi = 5 },
					new MufredatDersi { DersAdi = "Nesne Yönelimli Programlama", Kredi = 4 },
					new MufredatDersi { DersAdi = "Algoritmalar", Kredi = 3 },
					new MufredatDersi { DersAdi = "Lineer Cebir", Kredi = 3 },
					new MufredatDersi { DersAdi = "Türk Dili II", Kredi = 2 },
					new MufredatDersi { DersAdi = "İngilizce II", Kredi = 2 }
				},
				["3. Sınıf"] = new List<MufredatDersi>
				{
					// Zorunlu dersler (21 kredi) - öğrenci 3 seçmeli seçecek (9 kredi) = 30 kredi
					new MufredatDersi { DersAdi = "Veritabanı Sistemleri", Kredi = 4 },
					new MufredatDersi { DersAdi = "İşletim Sistemleri", Kredi = 4 },
					new MufredatDersi { DersAdi = "Bilgisayar Ağları", Kredi = 4 },
					new MufredatDersi { DersAdi = "Yazılım Mühendisliği", Kredi = 3 },
					new MufredatDersi { DersAdi = "Staj I", Kredi = 2 },
					new MufredatDersi { DersAdi = "Olasılık ve İstatistik", Kredi = 4 },
					// Seçmeli dersler (6 tane, her biri 3 kredi) - öğrenci 3'ünü seçecek
					new MufredatDersi { DersAdi = "Web Programlama", Kredi = 3 },
					new MufredatDersi { DersAdi = "Mobil Programlama", Kredi = 3 },
					new MufredatDersi { DersAdi = "Bilgisayar Grafikleri", Kredi = 3 },
					new MufredatDersi { DersAdi = "Yapay Zeka Temelleri", Kredi = 3 },
					new MufredatDersi { DersAdi = "Veri Madenciliği", Kredi = 3 },
					new MufredatDersi { DersAdi = "İnsan Bilgisayar Etkileşimi", Kredi = 3 }
				},
				["4. Sınıf"] = new List<MufredatDersi>
				{
					// Zorunlu dersler (21 kredi) - öğrenci 3 seçmeli seçecek (9 kredi) = 30 kredi
					new MufredatDersi { DersAdi = "Bitirme Projesi", Kredi = 6 },
					new MufredatDersi { DersAdi = "Yapay Zeka", Kredi = 4 },
					new MufredatDersi { DersAdi = "Makine Öğrenmesi", Kredi = 4 },
					new MufredatDersi { DersAdi = "Staj II", Kredi = 2 },
					new MufredatDersi { DersAdi = "Yazılım Proje Yönetimi", Kredi = 5 },
					// Seçmeli dersler (6 tane, her biri 3 kredi) - öğrenci 3'ünü seçecek
					new MufredatDersi { DersAdi = "Bilgi Güvenliği", Kredi = 3 },
					new MufredatDersi { DersAdi = "Dağıtık Sistemler", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli I", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli II", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli III", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli IV", Kredi = 3 }
				}
			};

			ViewBag.Mufredat = mufredat;
			
			// Toplam kredi hesaplama: Tüm sınıflar için 30 kredi
			// 3. ve 4. sınıflar için zorunlu + 3 seçmeli (9 kredi) = 30
			// 1. ve 2. sınıflar için de 30 kredi gösterilecek
			var toplamKrediler = new Dictionary<string, int>();
			foreach (var entry in mufredat)
			{
				if (entry.Key == "3. Sınıf" || entry.Key == "4. Sınıf")
				{
					// 3. ve 4. sınıflar: Zorunlu dersler + 3 seçmeli ders (9 kredi) = 30
					// İlk 6 ders zorunlu (3. sınıf), ilk 5 ders zorunlu (4. sınıf)
					var zorunluSayisi = entry.Key == "3. Sınıf" ? 6 : 5;
					var zorunluKredi = entry.Value.Take(zorunluSayisi).Sum(d => d.Kredi);
					toplamKrediler[entry.Key] = zorunluKredi + 9; // 3 seçmeli x 3 kredi = 9
				}
				else
				{
					// 1. ve 2. sınıflar: 30 kredi
					toplamKrediler[entry.Key] = 30;
				}
			}
			ViewBag.ToplamKredi = toplamKrediler;

			return View();
		}

		// Kullanıcı Yönetimi
		public async Task<IActionResult> Kullanicilar()
		{
			// Tüm öğrencileri getir
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			var ogrenciList = ogrenciler.OrderBy(o => o.Email).ToList();
			
			// Tüm öğretmenleri getir
			var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
			var ogretmenList = ogretmenler.OrderBy(o => o.Email).ToList();

			// Müfredat panelindeki ders listesini al
			var mufredatDersleri = GetMufredatDersleri();

			// Öğretmenlerin derslerini getir ve sadece müfredat panelindeki dersleri filtrele
			var tumOgretmenDersleri = await _context.DersProgramlari
				.Where(d => ogretmenList.Select(o => o.Id).Contains(d.OgretmenId))
				.ToListAsync();

			var ogretmenDersleri = tumOgretmenDersleri
				.Where(d => mufredatDersleri.ContainsKey(d.Sinif) && 
				           mufredatDersleri[d.Sinif].Contains(d.DersAdi))
				.ToList();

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
			
			// Sadece müfredat panelindeki dersleri göster
			var mufredatDersAdlari = mufredatDersleri.Values
				.SelectMany(d => d)
				.Distinct()
				.OrderBy(d => d)
				.ToList();
			ViewBag.Dersler = mufredatDersAdlari;
			
			return View();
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
		public async Task<IActionResult> OgretmenDersEkle(string ogretmenId, string dersAdi, string bolum, string sinif)
		{
			if (string.IsNullOrEmpty(ogretmenId) || string.IsNullOrEmpty(dersAdi) || string.IsNullOrEmpty(sinif))
			{
				TempData["Error"] = "Lütfen tüm alanları doldurunuz (Öğretmen, Ders, Sınıf).";
				return RedirectToAction("Kullanicilar");
			}

			// Bölüm her zaman Bilgisayar Mühendisliği
			var sabitBolum = "Bilgisayar Mühendisliği";

			// Öğretmenin bu bölüm-sınıf-ders kombinasyonuna zaten kayıtlı olup olmadığını kontrol et
			var mevcutDers = await _context.DersProgramlari
				.FirstOrDefaultAsync(d => d.OgretmenId == ogretmenId && d.DersAdi == dersAdi && d.Bolum == sabitBolum && d.Sinif == sinif);

			if (mevcutDers != null)
			{
				TempData["Error"] = "Bu öğretmen zaten bu bölüm ve sınıf için bu derse kayıtlı.";
				return RedirectToAction("Kullanicilar");
			}

			// Yeni ders programı ekle (gün ve saat boş, admin ders programı sayfasından düzenleyebilir)
			var yeniDers = new DersProgrami
			{
				OgretmenId = ogretmenId,
				DersAdi = dersAdi,
				Bolum = sabitBolum,
				Sinif = sinif,
				Gun = "",
				Saat = ""
			};

			_context.DersProgramlari.Add(yeniDers);
			await _context.SaveChangesAsync();

			TempData["Success"] = "Ders başarıyla eklendi. Ders programını (gün ve saat) düzenlemek için Ders Programı Yönetimi sayfasını kullanabilirsiniz.";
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

			ViewBag.DersKayitZamanlari = kayitZamanlari;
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

		// Aktif Dönem Yönetimi
		public async Task<IActionResult> AktifDonem()
		{
			var aktifDonem = await _context.AktifDonemler
				.Where(a => a.Aktif)
				.OrderByDescending(a => a.OlusturmaTarihi)
				.FirstOrDefaultAsync();

			// Eğer aktif dönem yoksa, otomatik olarak mevcut dönemi oluştur
			if (aktifDonem == null)
			{
				var (yil, donem) = GetCurrentAkademikDonem();
				aktifDonem = new AktifDonem
				{
					AkademikYil = yil,
					Donem = donem,
					Aktif = true,
					Durum = "Open", // Yeni dönem açık olarak başlar
					OlusturmaTarihi = DateTime.UtcNow,
					Aciklama = "Otomatik oluşturuldu"
				};
				_context.AktifDonemler.Add(aktifDonem);
				await _context.SaveChangesAsync();
			}

			// Tüm dönem geçmişini getir
			var tumDonemler = await _context.AktifDonemler
				.OrderByDescending(a => a.OlusturmaTarihi)
				.ToListAsync();

			ViewBag.AktifDonem = aktifDonem;
			ViewBag.TumDonemler = tumDonemler;
			return View();
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> AktifDonemGuncelle(int akademikYil, int donem, string? aciklama)
		{
			if (donem != 1 && donem != 2)
			{
				TempData["Error"] = "Dönem 1 (Güz) veya 2 (Bahar) olmalıdır.";
				return RedirectToAction("AktifDonem");
			}

			// Mevcut aktif dönemi al
			var mevcutAktifDonem = await _context.AktifDonemler
				.Where(a => a.Aktif)
				.OrderByDescending(a => a.OlusturmaTarihi)
				.FirstOrDefaultAsync();

			// Mevcut aktif dönemleri pasif yap
			var mevcutAktifDonemler = await _context.AktifDonemler
				.Where(a => a.Aktif)
				.ToListAsync();

			foreach (var mevcut in mevcutAktifDonemler)
			{
				mevcut.Aktif = false;
				mevcut.GuncellemeTarihi = DateTime.UtcNow;
			}

			// Yeni akademik yıl başlıyorsa (Güz dönemi ve yeni yıl > mevcut yıl) öğrenci sınıflarını güncelle
			bool sinifGuncellemesiYapildi = false;
			if (donem == 1 && mevcutAktifDonem != null && akademikYil > mevcutAktifDonem.AkademikYil)
			{
				sinifGuncellemesiYapildi = await OgrenciSiniflariniGuncelleAsync();
			}

			// Yeni aktif dönem oluştur
			var yeniAktifDonem = new AktifDonem
			{
				AkademikYil = akademikYil,
				Donem = donem,
				Aktif = true,
				Durum = "Open", // Yeni dönem açık olarak başlar
				OlusturmaTarihi = DateTime.UtcNow,
				Aciklama = aciklama
			};

			_context.AktifDonemler.Add(yeniAktifDonem);
			await _context.SaveChangesAsync();

			var successMessage = $"Aktif dönem {akademikYil}-{(donem == 1 ? "Güz" : "Bahar")} olarak güncellendi.";
			if (sinifGuncellemesiYapildi)
			{
				successMessage += " Öğrenci sınıfları otomatik olarak güncellendi (4. sınıf öğrencileri mezun oldu, diğer sınıflar bir üst sınıfa geçti).";
			}
			TempData["Success"] = successMessage;
			return RedirectToAction("AktifDonem");
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> DonemiKapat()
		{
			// Aktif dönemi al
			var aktifDonem = await _context.AktifDonemler
				.Where(a => a.Aktif)
				.OrderByDescending(a => a.OlusturmaTarihi)
				.FirstOrDefaultAsync();

			if (aktifDonem == null)
			{
				TempData["Error"] = "Aktif dönem bulunamadı.";
				return RedirectToAction("AktifDonem");
			}

			if (aktifDonem.Durum == "Closed")
			{
				TempData["Error"] = "Bu dönem zaten kapatılmış.";
				return RedirectToAction("AktifDonem");
			}

			// Dönemi kapat
			aktifDonem.Durum = "Closed";
			aktifDonem.KapanmaTarihi = DateTime.UtcNow;
			aktifDonem.GuncellemeTarihi = DateTime.UtcNow;

			// Tüm öğrenciler için dönem sonu kontrollerini çalıştır
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			var guncellenenSayisi = 0;

			foreach (var ogrenci in ogrenciler)
			{
				// Dönem tekrarı durumunu kontrol et ve güncelle
				var donemTekrarGerekli = CheckDonemTekrar(ogrenci.Id);
				if (ogrenci.DönemTekrarıGerekiyor != donemTekrarGerekli)
				{
					ogrenci.DönemTekrarıGerekiyor = donemTekrarGerekli;
					await _userManager.UpdateAsync(ogrenci);
					guncellenenSayisi++;
				}
			}

			await _context.SaveChangesAsync();

			var successMessage = $"Dönem başarıyla kapatıldı. {guncellenenSayisi} öğrencinin dönem tekrarı durumu güncellendi.";
			TempData["Success"] = successMessage;
			return RedirectToAction("AktifDonem");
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

		// Aktif dönemi getiren helper method (tüm controller'larda kullanılabilir)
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
	}
}

