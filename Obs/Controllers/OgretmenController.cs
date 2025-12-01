using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Obs.Data;
using Obs.Models;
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

		private const double AlLimit = 50.0; // Final notu 50'nin altında olan öğrenciler direkt FF alır

		public OgretmenController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
		{
			_context = context;
			_userManager = userManager;
		}

		public async Task<IActionResult> Index()
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğretmenin hangi sınıfın öğretmeni olduğunu email'den belirle
			var ogretmenSinifi = GetOgretmenSinifi(user.Email);
			if (string.IsNullOrEmpty(ogretmenSinifi))
			{
				ViewBag.Dersler = new List<object>();
				return View();
			}

			// Aktif akademik yıl ve dönemi belirle
			var (mevcutYil, mevcutDonem) = await GetAktifDonemAsync();

			// Müfredat panelindeki ders listesini al
			var mufredatDersleri = GetMufredatDersleri();

			// Öğretmenin derslerini getir (önce veritabanından çek, sonra bellekte filtrele)
			var tumDersler = await _context.DersProgramlari
				.Where(d => d.OgretmenId == user.Id)
				.ToListAsync();

			// Eski dummy dersleri filtrele (Ders 1.2, 1.3, 2.1, "1. Sınıf Ders 1-1" gibi) - bellekte
			var gecerliDersler = tumDersler
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase)) // "1. Sınıf Ders 1-1" formatını filtrele
				.ToList();

			// Sadece öğretmenin sınıfının derslerini ve müfredat panelindeki dersleri filtrele
			var filtrelenmisDersler = gecerliDersler
				.Where(d => d.Sinif == ogretmenSinifi && 
				           mufredatDersleri.ContainsKey(d.Sinif) && 
				           mufredatDersleri[d.Sinif].Contains(d.DersAdi))
				.ToList();

			// Dersleri DersAdi + Sinif'e göre grupla (her dersten birer tane, Donem hariç)
			// Aynı ders hem Güz hem Bahar'da olabilir, ama öğretmen panelinde sadece bir kez gösterilmeli
			// Güz dönemini tercih et (Donem = 1)
			var dersGruplari = filtrelenmisDersler
				.GroupBy(d => new { d.DersAdi, d.Sinif })
				.Select(g => g.OrderBy(d => d.Donem).First()) // Her gruptan Güz dönemini tercih et (Donem = 1)
				.OrderBy(d => d.Donem)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Her ders için öğrenci sayısını hesapla
			var dersler = new List<object>();
			var tumDersProgramiIds = new List<int>(); // Tüm derslerin DersProgramiId'lerini topla

			foreach (var ders in dersGruplari)
			{
				// Bu dersin tüm DersProgramiId'lerini bul (aynı ders hem Güz hem Bahar'da olabilir)
				// Hem Güz hem Bahar dönemindeki kayıtları dahil et
				var dersProgramiIds = filtrelenmisDersler
					.Where(d => d.DersAdi == ders.DersAdi && d.Sinif == ders.Sinif)
					.Select(d => d.Id)
					.ToList();

				tumDersProgramiIds.AddRange(dersProgramiIds);

				// Mevcut dönemde bu dersi alan öğrenciler (normal kayıtlar + alttan alan öğrenciler)
				// Hem Güz hem Bahar dönemindeki mevcut dönem kayıtlarını say
				// Alttan alan öğrenciler: Geçmiş dönemlerden FF almış ve şimdi tekrar alan öğrenciler
				// Bu öğrenciler zaten mevcut dönem kayıtlarında olduğu için ayrıca saymaya gerek yok
				var toplamOgrenciSayisi = await _context.OgrenciDersKayitlari
					.Where(k => dersProgramiIds.Contains(k.DersProgramiId) && 
					           k.AkademikYil == mevcutYil && 
					           k.Donem == mevcutDonem)
					.Select(k => k.StudentId)
					.Distinct()
					.CountAsync();

				dersler.Add(new
				{
					Ders = ders,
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

			ViewBag.Dersler = dersler;
			ViewBag.OgretmenSinifi = ogretmenSinifi;
			ViewBag.ToplamBenzersizOgrenciSayisi = toplamBenzersizOgrenciSayisi;
			return View();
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

		public async Task<IActionResult> DersNotlari(int id)
		{
			var user = await _userManager.GetUserAsync(User);
			if (user == null)
			{
				return RedirectToAction("Login", "Account");
			}

			// Öğretmenin hangi sınıfın öğretmeni olduğunu email'den belirle
			var ogretmenSinifi = GetOgretmenSinifi(user.Email);
			if (string.IsNullOrEmpty(ogretmenSinifi))
			{
				return NotFound();
			}

			// Öğretmen sadece kendi sınıfının derslerine erişebilir
			var ders = await _context.DersProgramlari.FirstOrDefaultAsync(d => d.Id == id && d.OgretmenId == user.Id && d.Sinif == ogretmenSinifi);
			if (ders == null)
			{
				return NotFound();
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

			var kayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.DersProgramiId == id)
				.ToListAsync();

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
					StudentAdSoyad = ogrenciler.ContainsKey(k.StudentId) ? (ogrenciler[k.StudentId].UserName ?? ogrenciler[k.StudentId].Email) : null,
					VizeNot = k.VizeNot,
					FinalNot = k.FinalNot,
					HamNot = k.HamNot,
					HarfNotu = k.HarfNotu
				}).OrderByDescending(x => x.FinalNot ?? x.HamNot ?? 0).ToList()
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

			// Öğretmenin hangi sınıfın öğretmeni olduğunu email'den belirle
			var ogretmenSinifi = GetOgretmenSinifi(user.Email);
			if (string.IsNullOrEmpty(ogretmenSinifi))
			{
				return NotFound();
			}

			// Öğretmen sadece kendi sınıfının derslerine erişebilir
			var ders = await _context.DersProgramlari.FirstOrDefaultAsync(d => d.Id == dersProgramiId && d.OgretmenId == user.Id && d.Sinif == ogretmenSinifi);
			if (ders == null)
			{
				return NotFound();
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

			var kayitIds = ogrenciler.Select(o => o.KayitId).ToList();
			var kayitlar = await _context.OgrenciDersKayitlari
				.Where(k => kayitIds.Contains(k.Id) && k.DersProgramiId == dersProgramiId)
				.ToListAsync();

			foreach (var kayit in kayitlar)
			{
				var input = ogrenciler.First(o => o.KayitId == kayit.Id);
				kayit.VizeNot = input.VizeNot;
				kayit.FinalNot = input.FinalNot;
				
				// Ham notu hesapla: Vize %40 + Final %60
				if (input.VizeNot.HasValue && input.FinalNot.HasValue)
				{
					kayit.HamNot = (int)Math.Round(input.VizeNot.Value * 0.4 + input.FinalNot.Value * 0.6);
				}
				else if (input.FinalNot.HasValue)
				{
					// Sadece final girildiyse, ham not = final (geçici)
					kayit.HamNot = input.FinalNot.Value;
				}
				else
				{
					kayit.HamNot = input.VizeNot;
				}

				// AL limit kontrolü (FinalNot'a göre)
				if (input.FinalNot.HasValue && input.FinalNot.Value < AlLimit)
				{
					kayit.HarfNotu = "FF";
				}
				else if (kayit.HamNot.HasValue && kayit.HamNot.Value < AlLimit)
				{
					kayit.HarfNotu = "FF";
				}
			}

			await _context.SaveChangesAsync();

			// Final notları girildiyse otomatik olarak harf notlarını hesapla
			var finalGirilenKayitlar = kayitlar.Where(k => k.FinalNot.HasValue && k.VizeNot.HasValue && string.IsNullOrEmpty(k.HarfNotu)).ToList();
			if (finalGirilenKayitlar.Any())
			{
				await ApplyBagilDegerlendirme(finalGirilenKayitlar);
				await _context.SaveChangesAsync();
				TempData["Success"] = "Notlar kaydedildi ve harf notları otomatik olarak hesaplandı.";
			}
			else
			{
				TempData["Success"] = "Notlar kaydedildi.";
			}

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

			var ders = await _context.DersProgramlari.FirstOrDefaultAsync(d => d.Id == dersProgramiId && d.OgretmenId == user.Id);
			if (ders == null)
			{
				return NotFound();
			}

			var kayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.DersProgramiId == dersProgramiId && k.VizeNot.HasValue && k.FinalNot.HasValue)
				.ToListAsync();

			if (!kayitlar.Any())
			{
				TempData["Error"] = "Bağıl değerlendirme için önce vize ve final notlarını giriniz.";
				return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
			}

			await ApplyBagilDegerlendirme(kayitlar);

			await _context.SaveChangesAsync();
			TempData["Success"] = "Bağıl değerlendirme tamamlandı ve harf notları güncellendi.";
			return RedirectToAction(nameof(DersNotlari), new { id = dersProgramiId });
		}

		private async Task ApplyBagilDegerlendirme(List<OgrenciDersKaydi> kayitlar)
		{
			int count = kayitlar.Count;
			// Çan sistemi Ham Not'a göre hesaplanır (Ham Not = Vize %40 + Final %60)
			// Önce Ham Not'ları hesapla
			foreach (var kayit in kayitlar)
			{
				if (kayit.VizeNot.HasValue && kayit.FinalNot.HasValue)
				{
					kayit.HamNot = (int)Math.Round(kayit.VizeNot.Value * 0.4 + kayit.FinalNot.Value * 0.6);
				}
			}

			var hamNotlar = kayitlar.Where(k => k.HamNot.HasValue).Select(k => k.HamNot!.Value).ToList();
			
			if (!hamNotlar.Any())
			{
				await Task.CompletedTask;
				return;
			}

			var mean = hamNotlar.Average();

			if (count >= 30)
			{
				var stdDev = CalculateStdDev(hamNotlar, mean);
				var band = GetTable1Band(mean);
				foreach (var kayit in kayitlar)
				{
					if (!kayit.HamNot.HasValue)
					{
						continue;
					}

					// AL limit kontrolü (FinalNot'a göre)
					if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
					{
						kayit.HarfNotu = "FF";
						continue;
					}

					var tScore = stdDev == 0 ? 50 : ((kayit.HamNot.Value - mean) / stdDev) * 10 + 50;
					kayit.HarfNotu = GetLetterFromTScore(band, tScore);
				}
			}
			else if (count >= 10)
			{
				var band = GetTable2Band(mean);
				AssignByPercentagesHamNot(kayitlar, band, hamNotlar);
			}
			else
			{
				foreach (var kayit in kayitlar)
				{
					if (kayit.HamNot.HasValue)
					{
						// AL limit kontrolü (FinalNot'a göre)
						if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
						{
							kayit.HarfNotu = "FF";
						}
						else
						{
							kayit.HarfNotu = kayit.HamNot.Value >= AlLimit ? "CC" : "FF";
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
			// HamNot'a göre sırala (Ham Not = Vize %40 + Final %60)
			var ordered = kayitlar.Where(k => k.HamNot.HasValue)
				.OrderByDescending(k => k.HamNot!.Value)
				.ToList();
			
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
					// AL limit kontrolü (FinalNot'a göre)
					if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
					{
						kayit.HarfNotu = "FF";
					}
					else
					{
						kayit.HarfNotu = kayit.HamNot!.Value < AlLimit ? "FF" : letters[i];
					}
				}
			}

			while (pos < ordered.Count)
			{
				var kayit = ordered[pos++];
				if (kayit.FinalNot.HasValue && kayit.FinalNot.Value < AlLimit)
				{
					kayit.HarfNotu = "FF";
				}
				else
				{
					kayit.HarfNotu = kayit.HamNot!.Value < AlLimit ? "FF" : "FF";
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
			var now = DateTime.UtcNow;
			if (now.Month >= 2 && now.Month <= 7)
			{
				return (now.Year, 2); // Bahar
			}

			return (now.Month >= 8 ? now.Year : now.Year - 1, 1); // Güz
		}
	}
}