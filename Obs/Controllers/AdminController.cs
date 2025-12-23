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
			var tumDerslerDbRaw = await _context.DersProgramlari.ToListAsync();
			var tumDersler = tumDerslerDbRaw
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
			var guncellenecekDersler = new List<DersProgrami>(); // Donem değeri güncellenecek dersler
			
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
					// ÖNEMLİ: Veritabanındaki tüm dersleri kontrol et (Donem değeri ne olursa olsun)
					// ÖNEMLİ: Ders adlarını trim et ve case-insensitive karşılaştır
					var dersAdiTrimmed = dersAdi?.Trim() ?? "";
					var dbDers = tumDersler.FirstOrDefault(d => 
						d.Sinif == sinif && 
						(d.DersAdi?.Trim() ?? "").Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase));
					
					if (dbDers != null)
					{
						// Veritabanında varsa onu kullan, ama müfredattaki bilgileri kullan
						dbDers.Kredi = kredi; // Müfredattaki kredi bilgisini kullan
						dbDers.IsSecmeli = isSecmeli; // Müfredattaki seçmeli bilgisini kullan
						// ÖNEMLİ: Veritabanındaki dersin Donem değerini de güncelle
						if (dbDers.Donem != aktifDonem)
						{
							dbDers.Donem = aktifDonem;
							guncellenecekDersler.Add(dbDers); // Toplu güncelleme için listeye ekle
						}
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
			
			// Toplu güncelleme: Donem değeri yanlış olan dersleri güncelle
			if (guncellenecekDersler.Any())
			{
				await _context.SaveChangesAsync();
			}
			
			// Duplicate'leri kaldır (aynı ders adı + sınıf + dönem)
			// SADECE müfredatta tanımlı dersler kalacak
			// ÖNEMLİ: Veritabanında olmayan dersler de (Id=0) listeye eklenmeli
			// ÖNEMLİ: Müfredattaki tüm ders adlarını normalize et (trim + case-insensitive)
			var normalizedMufredat = mufredatDersleri.ToDictionary(
				kvp => kvp.Key,
				kvp => new HashSet<string>(
					kvp.Value.Select(d => d?.Trim() ?? ""),
					StringComparer.OrdinalIgnoreCase
				)
			);
			
			// ÖNEMLİ: Duplicate kontrolünden ÖNCE, mufredatDersleriList'teki tüm derslerin müfredatta olduğundan emin ol
			// Ayrıca, ders adlarını normalize et (trim)
			var normalizedDersler = mufredatDersleriList
				.Select(d => {
					// Ders adını normalize et
					var normalizedDersAdi = d.DersAdi?.Trim() ?? "";
					// Yeni bir DersProgrami objesi oluştur (normalize edilmiş ders adı ile)
					return new DersProgrami
					{
						Id = d.Id,
						DersAdi = normalizedDersAdi, // Normalize edilmiş ders adı
						Sinif = d.Sinif,
						Bolum = d.Bolum,
						Donem = d.Donem,
						Kredi = d.Kredi,
						IsSecmeli = d.IsSecmeli,
						Kontenjan = d.Kontenjan
					};
				})
				.ToList();
			
			mufredatDersleriList = normalizedDersler
				.Where(d => {
					// Kredi kontrolü: Sadece müfredatta tanımlı dersler (kredi > 0)
					if (d.Kredi == 0)
						return false;
					
					// Müfredat kontrolü: Ders adı müfredatta olmalı
					var sinifNumarasi = ParseSinif(d.Sinif);
					if (!normalizedMufredat.ContainsKey(d.Sinif))
						return false;
					
					var mufredatList = normalizedMufredat[d.Sinif];
					// ÖNEMLİ: Ders adı zaten normalize edilmiş (trim edilmiş)
					var dersAdiTrimmed = d.DersAdi?.Trim() ?? "";
					// HashSet zaten case-insensitive (StringComparer.OrdinalIgnoreCase ile oluşturuldu)
					var dersMufredattaVar = mufredatList.Contains(dersAdiTrimmed);
					
					// ÖNEMLİ: Müfredatta varsa ve aktif dönemdeyse ekle (veritabanında olmasa bile)
					if (dersMufredattaVar)
					{
						var mufredatDonem = GetDonemFromDersAdi(dersAdiTrimmed, sinifNumarasi);
						// Aktif dönemdeki dersleri ekle
						return mufredatDonem == aktifDonem;
					}
					
					return false;
				})
				.GroupBy(d => new { 
					DersAdi = (d.DersAdi?.Trim() ?? "").ToUpperInvariant(), 
					d.Sinif, 
					d.Bolum, 
					d.Donem 
				})
				.Select(g => g.First())
				.ToList();

			// Her ders için öğrenci sayısını hesapla (aktif dönem) - SADECE DERS ALMA İŞLEMİNİ TAMAMLAYAN TEST ÖĞRENCİLERİ
			var dersKayitIstatistikleri = new List<object>();
			var dersProgramiIdMap = new Dictionary<string, int>(); // Ders adı + sınıf + dönem -> DersProgramiId
			
			// ÖNEMLİ: Trigger'a güvenmek yerine anlık öğrenci sayılarını veritabanından çekelim
			// Bu, "0" görünme sorununu kesin olarak çözer
			var anlikOgrenciSayilari = await _context.OgrenciDersKayitlari
				.Where(k => k.AkademikYil == aktifYil && k.Donem == aktifDonem)
				.GroupBy(k => k.DersProgramiId)
				.Select(g => new { DersProgramiId = g.Key, Sayi = g.Count() })
				.ToDictionaryAsync(x => x.DersProgramiId, x => x.Sayi);
			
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

				// Bu derse kayıtlı toplam öğrenci sayısını hesapla
				// Trigger'a güvenme, manuel hesaplanan dictionary'den al
				int ogrenciSayisi = 0;
				if (ders.Id > 0 && anlikOgrenciSayilari.ContainsKey(ders.Id))
				{
					ogrenciSayisi = anlikOgrenciSayilari[ders.Id];
				}
				else if (ders.Id > 0)
				{
					// ID var ama listede yoksa 0'dır
					ogrenciSayisi = 0;
				}
				else
				{
					// Veritabanında olmayan dersler için (Id=0), öğrenci sayısı 0'dır
					ogrenciSayisi = 0;
					
					// Ancak, benzer isimdeki (farklı section) derslerin toplamını bulmaya çalışabiliriz
					// Bu daha gelişmiş bir mantık olurdu, şimdilik basit tutalım.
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
					SecmeliDersSecenekleri = (List<string>)null, // Zorunlu dersler için null
					SecmeliDersDetaylari = (List<dynamic>)null, // Zorunlu dersler için null
					GrupToplamKontenjan = 0 // Zorunlu dersler için 0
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
				string secmeliDersGrubuAdi;
				var donemAdi = aktifDonem == 1 ? "Güz" : "Bahar";
				
				if (sinifNumarasi == 3)
				{
					if (aktifDonem == 1)
					{
						// 3. sınıf Güz: I, II, III
						var secmeliDersNumarasi = grupId;
						secmeliDersGrubuAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(secmeliDersNumarasi)}";
					}
					else
					{
						// 3. sınıf Bahar: III, IV, Üniversite Seçmeli Ders II
						if (grupId == 1)
						{
							secmeliDersGrubuAdi = "Seçmeli Ders III";
						}
						else if (grupId == 2)
						{
							secmeliDersGrubuAdi = "Seçmeli Ders IV";
						}
						else if (grupId == 3)
						{
							secmeliDersGrubuAdi = "Üniversite Seçmeli Ders II";
						}
						else
						{
							var secmeliDersNumarasi = grupId + 3;
							secmeliDersGrubuAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(secmeliDersNumarasi)}";
						}
					}
				}
				else if (sinifNumarasi == 4)
				{
					// 4. sınıf için: Grup adını direkt belirle (veritabanına güvenme, doğru grup adlarını kullan)
					if (aktifDonem == 1)
					{
						// 4. Sınıf Güz: Seçmeli Ders V, VI, Üniversite Seçmeli Ders III
						if (grupId == 1) secmeliDersGrubuAdi = "Seçmeli Ders V";
						else if (grupId == 2) secmeliDersGrubuAdi = "Seçmeli Ders VI";
						else if (grupId == 3) secmeliDersGrubuAdi = "Üniversite Seçmeli Ders III";
						else
						{
							var secmeliDersNumarasi = grupId + 4;
					secmeliDersGrubuAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(secmeliDersNumarasi)}";
						}
					}
					else
					{
						// 4. Sınıf Bahar: Seçmeli Ders VII, Fakülte Teknik Seçmeli Ders, Üniversite Seçmeli Ders IV
						if (grupId == 1) secmeliDersGrubuAdi = "Seçmeli Ders VII";
						else if (grupId == 2) secmeliDersGrubuAdi = "Fakülte Teknik Seçmeli Ders";
						else if (grupId == 3) secmeliDersGrubuAdi = "Üniversite Seçmeli Ders IV";
						else
						{
							var secmeliDersNumarasi = grupId + 6;
							secmeliDersGrubuAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(secmeliDersNumarasi)}";
						}
					}
				}
				else
				{
					// Diğer sınıflar için varsayılan
					var secmeliDersNumarasi = grupId;
					secmeliDersGrubuAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(secmeliDersNumarasi)}";
				}
				
				// Her ders için ayrı ayrı öğrenci sayısı, kontenjan ve doluluk oranı hesapla
				var secmeliDersDetaylari = new List<dynamic>();
				
				foreach (var ders in grupDersleri)
				{
					// Bu derse kayıtlı öğrenci sayısı
					var dersOgrenciSayisi = await _context.OgrenciDersKayitlari
						.Where(k => k.DersProgramiId == ders.Id && 
						           k.AkademikYil == aktifYil && 
						           k.Donem == aktifDonem)
						.CountAsync();
					
					// Bu dersin kontenjanı
					var dersKontenjan = ders.Kontenjan;
					
					// Bu dersin doluluk oranı
					var dersDoluOran = dersKontenjan > 0 ? (double)dersOgrenciSayisi / dersKontenjan * 100 : 0;
					
					secmeliDersDetaylari.Add(new
					{
						DersAdi = ders.DersAdi,
						DersProgramiId = ders.Id,
						Kontenjan = dersKontenjan,
						OgrenciSayisi = dersOgrenciSayisi,
						DoluOran = dersDoluOran
					});
					
					// Her ders için DersProgramiId'yi map'e ekle
					var dersKey = $"{ders.DersAdi}_{sinif}_{aktifDonem}";
					if (!dersProgramiIdMap.ContainsKey(dersKey) && ders.Id > 0)
					{
						dersProgramiIdMap[dersKey] = ders.Id;
					}
				}
				
				// Grubun toplam öğrenci sayısını hesapla (her iki ders için - benzersiz öğrenciler)
				var grupDersProgramiIds = grupDersleri.Select(d => d.Id).ToList();
				var grupOgrenciSayisi = await _context.OgrenciDersKayitlari
					.Where(k => grupDersProgramiIds.Contains(k.DersProgramiId) && 
					           k.AkademikYil == aktifYil && 
					           k.Donem == aktifDonem)
					.Select(k => k.StudentId)
					.Distinct()
					.CountAsync();
				
				// Grup toplam kontenjan ve doluluk oranı hesapla
				var grupToplamKontenjan = secmeliDersDetaylari.Sum(d => (int)d.Kontenjan);
				var grupToplamDoluOran = grupToplamKontenjan > 0 ? (double)grupOgrenciSayisi / grupToplamKontenjan * 100 : 0;
				
				dersKayitIstatistikleri.Add(new
				{
					DersAdi = secmeliDersGrubuAdi,
					Sinif = sinif,
					Donem = donemAdi,
					Kredi = grupDersleri.First().Kredi, // Her ders 3 kredi
					IsSecmeli = true,
					Kontenjan = 0, // Artık grup kontenjanı kullanılmıyor, her ders için ayrı kontenjan var
					OgrenciSayisi = grupOgrenciSayisi, // Grup toplam öğrenci sayısı (benzersiz)
					DoluOran = grupToplamDoluOran, // Grup toplam doluluk oranı
					DersProgramiId = 0, // Artık grup DersProgramiId kullanılmıyor, her ders için ayrı ID var
					SecmeliDersSecenekleri = grupDersleri.Select(d => d.DersAdi).ToList(), // Alt seçenekler
					SecmeliDersDetaylari = secmeliDersDetaylari, // Her ders için ayrı kontenjan, öğrenci sayısı ve doluluk oranı
					GrupToplamKontenjan = grupToplamKontenjan // Grup toplam kontenjan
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
					
					// Zorunlu dersler için müfredat kontrolü yap (veritabanındaki donem değeri yanlış olabilir)
					var sinifNumarasiForMufredat = ParseSinif(sinif);
					var mufredatDonemForDers = GetDonemFromDersAdi(dersAdi, sinifNumarasiForMufredat);
					
					// ÖNEMLİ: Müfredatta aktif dönemdeki dersleri göster (veritabanında olmasa bile)
					if (mufredatDonemForDers == aktifDonem)
					{
						return true;
					}
					
					// 3. sınıf Bahar derslerinin Güz döneminde gösterilmemesini garanti et
					if (aktifDonem == 1 && sinif.Contains("3. Sınıf", StringComparison.OrdinalIgnoreCase))
					{
						// Eğer müfredatta bu ders Bahar dönemindeyse, Güz döneminde gösterme
						if (mufredatDonemForDers == 2)
							return false;
					}
					
					// "Otomata Teorisi" gibi Bahar dönemindeki derslerin Güz döneminde gösterilmemesini garanti et
					if (aktifDonem == 1 && dersAdi.Contains("Otomata Teorisi", StringComparison.OrdinalIgnoreCase))
					{
						return false;
					}
					
					// Müfredat kontrolü başarısız olduysa, veritabanındaki donem değerine bak (geriye dönük uyumluluk için)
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
							: null,
						SecmeliDersDetaylari = ((dynamic)d).SecmeliDersDetaylari != null
							? ((IEnumerable<dynamic>)((dynamic)d).SecmeliDersDetaylari)
							: null,
						GrupToplamKontenjan = ((dynamic)d).GrupToplamKontenjan != null
							? ((int)((dynamic)d).GrupToplamKontenjan)
							: 0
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
			
			// ÖNEMLİ: Veritabanındaki tüm 3. sınıf derslerini de kontrol et (müfredatta olmasa bile)
			// Çünkü bazı dersler veritabanında farklı isimle kayıtlı olabilir
			var veritabani3SinifDersleri = tumDerslerDb
				.Where(d => d.Sinif == "3. Sınıf")
				.ToList();
			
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
					// ÖNEMLİ: "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir, seçmeli değil!
					var isSecmeli = (dersAdi.Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) || 
					                  dersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase)) &&
					                 !dersAdi.Contains("Seçmeli Tasarım", StringComparison.OrdinalIgnoreCase);
					
					// Veritabanında bu ders var mı kontrol et (Donem kontrolü yapmadan, sadece ders adı ve sınıf)
					// ÖNEMLİ: Ders adlarını trim et ve case-insensitive karşılaştır (veritabanında boşluk olabilir)
					var dersAdiTrimmed = dersAdi?.Trim() ?? "";
					var dbDers = tumDerslerDb.FirstOrDefault(d => 
						d.Sinif == sinif && 
						(d.DersAdi?.Trim() ?? "").Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase));
					
					// Eğer bulunamadıysa, benzer isimli dersleri de kontrol et (özel durumlar için)
					if (dbDers == null && sinif == "3. Sınıf" && aktifDonem == 2)
					{
						// "Kontrol Sistemleri" ve "Algoritmaların Tasarımı ve Analizi" için özel kontrol
						if (dersAdiTrimmed.Contains("Kontrol Sistemleri", StringComparison.OrdinalIgnoreCase))
						{
							dbDers = veritabani3SinifDersleri.FirstOrDefault(d => 
								(d.DersAdi?.Trim() ?? "").Contains("Kontrol", StringComparison.OrdinalIgnoreCase) &&
								(d.DersAdi?.Trim() ?? "").Contains("Sistem", StringComparison.OrdinalIgnoreCase));
						}
						else if (dersAdiTrimmed.Contains("Algoritmaların Tasarımı", StringComparison.OrdinalIgnoreCase))
						{
							dbDers = veritabani3SinifDersleri.FirstOrDefault(d => 
								(d.DersAdi?.Trim() ?? "").Contains("Algoritma", StringComparison.OrdinalIgnoreCase) &&
								((d.DersAdi?.Trim() ?? "").Contains("Tasarım", StringComparison.OrdinalIgnoreCase) ||
								 (d.DersAdi?.Trim() ?? "").Contains("Analiz", StringComparison.OrdinalIgnoreCase)));
						}
					}
					
					if (dbDers != null)
					{
						// Veritabanında varsa onu kullan, müfredattaki bilgileri güncelle
						// ÖNEMLİ: "Seçmeli Tasarım I" ve "Seçmeli Tasarım II" zorunlu derslerdir, seçmeli değil!
						// Veritabanındaki IsSecmeli değerine güvenme, müfredattaki değeri kullan
						dbDers.Kredi = kredi;
						dbDers.IsSecmeli = isSecmeli; // Müfredattan belirlenen değeri kullan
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
			
			// Duplicate'leri kaldır (aynı ders adı + sınıf + dönem)
			// ÖNEMLİ: Donem kontrolü de yapılmalı (aynı ders adı farklı dönemlerde olabilir)
			mufredatDersleriList = mufredatDersleriList
				.GroupBy(d => new { d.DersAdi, d.Sinif, d.Donem })
				.Select(g => g.First())
				.OrderBy(d => d.Sinif)
				.ThenBy(d => d.Donem)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// ÖNEMLİ: Veritabanındaki seçmeli dersleri grup bazında ekle
			// Seçmeli dersler veritabanında gerçek isimleriyle kayıtlı (ör: "Makine Öğrenmesi", "Mobil Uygulama Geliştirme")
			// Ancak sınav tarihi yönetiminde grup adlarıyla gösterilmeli (ör: "Seçmeli Ders III", "Seçmeli Ders IV")
			var veritabaniSecmeliDersler = await _context.DersProgramlari
				.Where(d => d.IsSecmeli == true && 
				           d.Donem == aktifDonem &&
				           (d.Sinif == "3. Sınıf" || d.Sinif == "4. Sınıf"))
				.ToListAsync();

			// Seçmeli dersleri SecmeliGrupId'ye göre grupla
			var secmeliDersGruplari = veritabaniSecmeliDersler
				.Where(d => d.SecmeliGrupId.HasValue)
				.GroupBy(d => new { d.Sinif, d.SecmeliGrupId, d.Bolum })
				.ToList();

			// Her grup için grup adını belirle ve ekle
			foreach (var grup in secmeliDersGruplari)
			{
				var sinif = grup.Key.Sinif;
				var grupId = grup.Key.SecmeliGrupId.Value;
				var bolum = grup.Key.Bolum ?? "Bilgisayar Mühendisliği";
				var sinifNumarasi = ParseSinif(sinif);

				// Grup adını belirle (müfredattaki genel isimler)
				string grupAdi = "";
				if (sinif == "3. Sınıf" && aktifDonem == 1)
				{
					// 3. Sınıf Güz: Seçmeli Ders I, II, Üniversite Seçmeli Ders I
					if (grupId == 1) grupAdi = "Seçmeli Ders I";
					else if (grupId == 2) grupAdi = "Seçmeli Ders II";
					else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders I";
				}
				else if (sinif == "3. Sınıf" && aktifDonem == 2)
				{
					// 3. Sınıf Bahar: Seçmeli Ders III, IV, Üniversite Seçmeli Ders II
					if (grupId == 1) grupAdi = "Seçmeli Ders III";
					else if (grupId == 2) grupAdi = "Seçmeli Ders IV";
					else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders II";
				}
				else if (sinif == "4. Sınıf" && aktifDonem == 1)
				{
					// 4. Sınıf Güz: Seçmeli Ders V, VI, Üniversite Seçmeli Ders III
					if (grupId == 1) grupAdi = "Seçmeli Ders V";
					else if (grupId == 2) grupAdi = "Seçmeli Ders VI";
					else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders III";
				}
				else if (sinif == "4. Sınıf" && aktifDonem == 2)
				{
					// 4. Sınıf Bahar: Seçmeli Ders VII, Fakülte Teknik Seçmeli Ders, Üniversite Seçmeli Ders IV
					if (grupId == 1) grupAdi = "Seçmeli Ders VII";
					else if (grupId == 2) grupAdi = "Fakülte Teknik Seçmeli Ders";
					else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders IV";
				}

				// Eğer grup adı belirlenemediyse, atla
				if (string.IsNullOrEmpty(grupAdi))
					continue;

				// Bu grup adı zaten müfredat listesinde var mı kontrol et
				var zatenVarMi = mufredatDersleriList.Any(d => 
					d.Sinif == sinif && 
					(d.DersAdi?.Trim() ?? "").Equals(grupAdi.Trim(), StringComparison.OrdinalIgnoreCase));

				if (!zatenVarMi)
				{
					// Grubun ilk dersini al (ID için)
					var grupDersleri = grup.ToList();
					var ilkDers = grupDersleri.FirstOrDefault();
					
					if (ilkDers != null)
					{
						// Kredi bilgisini al (varsa müfredattan, yoksa varsayılan 3)
						var kredi = 3;
						if (krediHaritasi.ContainsKey(sinif) && 
						    krediHaritasi[sinif].ContainsKey(grupAdi))
						{
							kredi = krediHaritasi[sinif][grupAdi];
						}

						mufredatDersleriList.Add(new DersProgrami
						{
							Id = ilkDers.Id, // Grubun ilk dersinin ID'sini kullan
							DersAdi = grupAdi, // Grup adını kullan
							Sinif = sinif,
							Bolum = bolum,
							Donem = aktifDonem,
							Kredi = kredi,
							IsSecmeli = true
						});
					}
				}
			}

			// SecmeliGrupId olmayan seçmeli dersleri de ekle (grup dışı seçmeli dersler)
			// ÖNEMLİ: Yanlış ders adlarını filtrele (Seçmeli Ders X, XI, XII gibi)
			var yanlisDersAdlari = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"Seçmeli Ders VIII", // 4. Sınıf Güz için yanlış
				"Seçmeli Ders IX",   // 4. Sınıf Güz için yanlış
				"Seçmeli Ders X",    // 4. Sınıf Güz için yanlış
				"Seçmeli Ders XI",   // 4. Sınıf Güz için yanlış
				"Seçmeli Ders XII"   // 4. Sınıf Güz için yanlış
			};
			
			var gruplanmamisSecmeliDersler = veritabaniSecmeliDersler
				.Where(d => !d.SecmeliGrupId.HasValue &&
				           !yanlisDersAdlari.Contains(d.DersAdi ?? ""))
				.ToList();

			foreach (var secmeliDers in gruplanmamisSecmeliDersler)
			{
				// Bu ders zaten müfredat listesinde var mı kontrol et (aynı sınıf ve dönem için)
				// ÖNEMLİ: Sadece aktif dönemdeki dersleri kontrol et
				if (secmeliDers.Donem != aktifDonem)
					continue;
				
				// Yanlış ders adlarını filtrele
				if (yanlisDersAdlari.Contains(secmeliDers.DersAdi ?? ""))
					continue;
					
				var zatenVarMi = mufredatDersleriList.Any(d => 
					d.Sinif == secmeliDers.Sinif && 
					d.Donem == aktifDonem &&
					(d.DersAdi?.Trim() ?? "").Equals(secmeliDers.DersAdi?.Trim() ?? "", StringComparison.OrdinalIgnoreCase));

				if (!zatenVarMi)
				{
					// Kredi bilgisini al (varsa müfredattan, yoksa varsayılan 3)
					var kredi = secmeliDers.Kredi > 0 ? secmeliDers.Kredi : 3;
					if (krediHaritasi.ContainsKey(secmeliDers.Sinif) && 
					    krediHaritasi[secmeliDers.Sinif].ContainsKey(secmeliDers.DersAdi))
					{
						kredi = krediHaritasi[secmeliDers.Sinif][secmeliDers.DersAdi];
					}

					mufredatDersleriList.Add(new DersProgrami
					{
						Id = secmeliDers.Id,
						DersAdi = secmeliDers.DersAdi,
						Sinif = secmeliDers.Sinif,
						Bolum = secmeliDers.Bolum ?? "Bilgisayar Mühendisliği",
						Donem = aktifDonem,
						Kredi = kredi,
						IsSecmeli = true
					});
				}
			}

			// Tekrar duplicate'leri kaldır (seçmeli dersler eklenince tekrar kontrol)
			// ÖNEMLİ: Donem kontrolü de yapılmalı (aynı ders adı farklı dönemlerde olabilir)
			// ÖNEMLİ: Yanlış ders adlarını filtrele (Seçmeli Ders X, XI, XII gibi)
			var yanlisDersAdlariFiltre = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
			{
				"Seçmeli Ders VIII", // 4. Sınıf Güz için yanlış
				"Seçmeli Ders IX",   // 4. Sınıf Güz için yanlış
				"Seçmeli Ders X",    // 4. Sınıf Güz için yanlış
				"Seçmeli Ders XI",   // 4. Sınıf Güz için yanlış
				"Seçmeli Ders XII"   // 4. Sınıf Güz için yanlış
			};
			
			mufredatDersleriList = mufredatDersleriList
				.Where(d => !yanlisDersAdlariFiltre.Contains(d.DersAdi ?? ""))
				.GroupBy(d => new { d.DersAdi, d.Sinif, d.Donem })
				.Select(g => g.First())
				.OrderBy(d => d.Sinif)
				.ThenBy(d => d.Donem)
				.ThenBy(d => d.DersAdi)
				.ToList();

			// Tüm sınav tarihlerini getir
			var tumSinavTarihleri = await _context.SinavTarihleri
				.ToListAsync();
			
			// Tüm ders programı ID'lerini önceden hazırla (ders adına göre)
			var dersAdiToIdsMap = new Dictionary<string, List<int>>();
			
			// Seçmeli ders grupları için grup ID'den ders ID'lere mapping
			var secmeliGrupIdToIdsMap = new Dictionary<int, List<int>>();
			foreach (var grup in secmeliDersGruplari)
			{
				var grupId = grup.Key.SecmeliGrupId.Value;
				if (!secmeliGrupIdToIdsMap.ContainsKey(grupId))
				{
					secmeliGrupIdToIdsMap[grupId] = grup.Select(d => d.Id).ToList();
				}
			}
			
			foreach (var ders in mufredatDersleriList)
			{
				var key = $"{ders.DersAdi}_{ders.Sinif}_{ders.Bolum}";
				if (!dersAdiToIdsMap.ContainsKey(key))
				{
					var ids = new List<int>();
					if (ders.Id > 0)
					{
						ids.Add(ders.Id);
						
						// Eğer bu bir seçmeli ders grubu adıysa (ör: "Seçmeli Ders III"), grup içindeki tüm derslerin ID'lerini de ekle
						if (ders.IsSecmeli && ders.Id > 0)
						{
							// Bu ID'ye sahip dersin SecmeliGrupId'sini bul
							var dbDers = tumDerslerDb.FirstOrDefault(d => d.Id == ders.Id);
							if (dbDers != null && dbDers.SecmeliGrupId.HasValue)
							{
								var grupId = dbDers.SecmeliGrupId.Value;
								if (secmeliGrupIdToIdsMap.ContainsKey(grupId))
								{
									// Grubun tüm derslerinin ID'lerini ekle
									ids.AddRange(secmeliGrupIdToIdsMap[grupId]);
									ids = ids.Distinct().ToList();
								}
							}
						}
					}
					else
					{
						// Veritabanında bu ders adına sahip tüm dersleri bul
						// ÖNEMLİ: Ders adlarını trim et ve case-insensitive karşılaştır
						var dersAdiTrimmed = ders.DersAdi?.Trim() ?? "";
						
						// Seçmeli ders grubu adıysa (ör: "Seçmeli Ders III"), grup içindeki tüm dersleri bul
						if (ders.IsSecmeli && (dersAdiTrimmed.Contains("Seçmeli Ders", StringComparison.OrdinalIgnoreCase) || 
						                        dersAdiTrimmed.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase)))
						{
							// Grup adından grup ID'sini belirle
							int? grupId = null;
							if (ders.Sinif == "3. Sınıf" && aktifDonem == 1)
							{
								if (dersAdiTrimmed.Contains("Seçmeli Ders I", StringComparison.OrdinalIgnoreCase) && !dersAdiTrimmed.Contains("II"))
									grupId = 1;
								else if (dersAdiTrimmed.Contains("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
									grupId = 2;
								else if (dersAdiTrimmed.Contains("Üniversite Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
									grupId = 3;
							}
							else if (ders.Sinif == "3. Sınıf" && aktifDonem == 2)
							{
								if (dersAdiTrimmed.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase) && !dersAdiTrimmed.Contains("IV"))
									grupId = 1;
								else if (dersAdiTrimmed.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
									grupId = 2;
								else if (dersAdiTrimmed.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
									grupId = 3;
							}
							else if (ders.Sinif == "4. Sınıf" && aktifDonem == 1)
							{
								if (dersAdiTrimmed.Contains("Seçmeli Ders V", StringComparison.OrdinalIgnoreCase) && !dersAdiTrimmed.Contains("VI"))
									grupId = 1;
								else if (dersAdiTrimmed.Contains("Seçmeli Ders VI", StringComparison.OrdinalIgnoreCase))
									grupId = 2;
								else if (dersAdiTrimmed.Contains("Üniversite Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
									grupId = 3;
							}
							else if (ders.Sinif == "4. Sınıf" && aktifDonem == 2)
							{
								// 4. Sınıf Bahar: Seçmeli Ders VII, Fakülte Teknik Seçmeli Ders, Üniversite Seçmeli Ders IV
								if (dersAdiTrimmed.Contains("Seçmeli Ders VII", StringComparison.OrdinalIgnoreCase) && !dersAdiTrimmed.Contains("VIII") && !dersAdiTrimmed.Contains("IX"))
									grupId = 1;
								else if (dersAdiTrimmed.Contains("Fakülte Teknik Seçmeli Ders", StringComparison.OrdinalIgnoreCase))
									grupId = 2;
								else if (dersAdiTrimmed.Contains("Üniversite Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
									grupId = 3;
								// Eski sistem için geriye dönük uyumluluk
								else if (dersAdiTrimmed.Contains("Seçmeli Ders VIII", StringComparison.OrdinalIgnoreCase) && !dersAdiTrimmed.Contains("IX"))
									grupId = 2;
								else if (dersAdiTrimmed.Contains("Seçmeli Ders IX", StringComparison.OrdinalIgnoreCase))
									grupId = 3;
							}
							
							// Grup ID bulunduysa, grup içindeki tüm derslerin ID'lerini ekle
							if (grupId.HasValue && secmeliGrupIdToIdsMap.ContainsKey(grupId.Value))
							{
								ids.AddRange(secmeliGrupIdToIdsMap[grupId.Value]);
							}
							else
							{
								// Grup ID bulunamadıysa, ders adına göre bul
								var dbDersler = tumDerslerDb
									.Where(dp => (dp.DersAdi?.Trim() ?? "").Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase) && 
									            dp.Sinif == ders.Sinif && 
									            dp.Bolum == ders.Bolum)
									.Select(dp => dp.Id)
									.ToList();
								ids.AddRange(dbDersler);
							}
						}
						else
						{
							// Normal dersler için
						var dbDersler = tumDerslerDb
							.Where(dp => (dp.DersAdi?.Trim() ?? "").Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase) && 
							            dp.Sinif == ders.Sinif && 
							            dp.Bolum == ders.Bolum)
							.Select(dp => dp.Id)
							.ToList();
						
						// Eğer bulunamadıysa, benzer isimli dersleri de kontrol et (özel durumlar için)
						if (!dbDersler.Any() && ders.Sinif == "3. Sınıf" && aktifDonem == 2)
						{
							// "Kontrol Sistemleri" ve "Algoritmaların Tasarımı ve Analizi" için özel kontrol
							if (dersAdiTrimmed.Contains("Kontrol Sistemleri", StringComparison.OrdinalIgnoreCase))
							{
								var benzerDersler = tumDerslerDb
									.Where(dp => dp.Sinif == "3. Sınıf" &&
									            (dp.DersAdi?.Trim() ?? "").Contains("Kontrol", StringComparison.OrdinalIgnoreCase) &&
									            (dp.DersAdi?.Trim() ?? "").Contains("Sistem", StringComparison.OrdinalIgnoreCase))
									.Select(dp => dp.Id)
									.ToList();
								dbDersler.AddRange(benzerDersler);
							}
							else if (dersAdiTrimmed.Contains("Algoritmaların Tasarımı", StringComparison.OrdinalIgnoreCase))
							{
								var benzerDersler = tumDerslerDb
									.Where(dp => dp.Sinif == "3. Sınıf" &&
									            (dp.DersAdi?.Trim() ?? "").Contains("Algoritma", StringComparison.OrdinalIgnoreCase) &&
									            ((dp.DersAdi?.Trim() ?? "").Contains("Tasarım", StringComparison.OrdinalIgnoreCase) ||
									             (dp.DersAdi?.Trim() ?? "").Contains("Analiz", StringComparison.OrdinalIgnoreCase)))
									.Select(dp => dp.Id)
									.ToList();
								dbDersler.AddRange(benzerDersler);
							}
						}
						
						ids.AddRange(dbDersler);
					}
					}
					dersAdiToIdsMap[key] = ids.Distinct().ToList();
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
				var butTarihi = tumSinavTarihleri.FirstOrDefault(s => 
					dersProgramiIds.Contains(s.DersProgramiId) && s.SinavTipi == "Büt");
				
				// Ders programı ID'sini belirle (eğer birden fazla varsa ilkini kullan, yoksa 0)
				var dersProgramiId = dersProgramiIds.Any() ? dersProgramiIds.First() : 0;
				
				// Görüntüleme için ders adını dönüştür (3. sınıf Bahar seçmeli dersleri için)
				// Roma rakamları kullanılacak, dönüştürme gerekmiyor
				var goruntulemeDersAdi = ders.DersAdi;
				
				// Ders adını görüntüleme için güncelle
				var goruntulemeDers = new DersProgrami
				{
					Id = ders.Id,
					DersAdi = goruntulemeDersAdi,
					Sinif = ders.Sinif,
					Bolum = ders.Bolum,
					Donem = ders.Donem,
					Kredi = ders.Kredi,
					IsSecmeli = ders.IsSecmeli
				};
				
				return new
				{
					Ders = goruntulemeDers,
					DersProgramiIds = dersProgramiIds, // Tüm ID'leri de gönder
					VizeTarihi = vizeTarihi,
					FinalTarihi = finalTarihi,
					ButTarihi = butTarihi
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
		if (sinavTipi != "Vize" && sinavTipi != "Final" && sinavTipi != "Büt")
			{
			TempData["Error"] = "Sınav tipi 'Vize', 'Final' veya 'Büt' olmalıdır.";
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

			// Seçmeli ders grubu kontrolü: Eğer bu ders seçmeli bir ders grubu ise,
			// aynı grubun altındaki TÜM dersler için de aynı sınav tarihini ekle/güncelle
			List<int> hedefDersProgramiIds = new List<int> { dersProgramiId };
			
			if (dersProgrami.IsSecmeli)
			{
				int? secmeliGrupId = dersProgrami.SecmeliGrupId;
				
				// Eğer SecmeliGrupId yoksa, ders adına göre belirle (Seçmeli Ders IV gibi grup adları için)
				if (!secmeliGrupId.HasValue)
				{
					if (dersProgrami.Sinif == "3. Sınıf" && dersProgrami.Donem == 2)
					{
						if (dersProgrami.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
							secmeliGrupId = 1;
						else if (dersProgrami.DersAdi.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
							secmeliGrupId = 2;
						else if (dersProgrami.DersAdi.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
							secmeliGrupId = 3;
					}
					else if (dersProgrami.Sinif == "3. Sınıf" && dersProgrami.Donem == 1)
					{
						if (dersProgrami.DersAdi.Contains("Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
							secmeliGrupId = 1;
						else if (dersProgrami.DersAdi.Contains("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
							secmeliGrupId = 2;
						else if (dersProgrami.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
							secmeliGrupId = 3;
					}
					else if (dersProgrami.Sinif == "4. Sınıf")
					{
						// 4. sınıf için Roma rakamından grup ID'sini belirle
						var romaRakamiMatch = System.Text.RegularExpressions.Regex.Match(
							dersProgrami.DersAdi, 
							@"(XII|XI|X|IX|VIII|VII|VI|IV|III|II|I)");
						
						if (romaRakamiMatch.Success)
						{
							var romaRakami = romaRakamiMatch.Value;
							var numara = GetRomaRakamindanNumara(romaRakami);
							
							if (numara >= 7 && numara <= 9)
								secmeliGrupId = numara - 6; // 7->1, 8->2, 9->3
							else if (numara >= 10 && numara <= 12)
								secmeliGrupId = numara - 9; // 10->1, 11->2, 12->3
						}
					}
				}
				
				if (secmeliGrupId.HasValue)
				{
					// Aynı SecmeliGrupId, Sinif ve Bolum'e sahip tüm dersleri bul
					var grupDersleri = await _context.DersProgramlari
						.Where(d => d.IsSecmeli &&
						           d.SecmeliGrupId == secmeliGrupId.Value &&
						           d.Sinif == dersProgrami.Sinif &&
						           d.Bolum == dersProgrami.Bolum)
						.Select(d => d.Id)
						.ToListAsync();
					
					// Eğer grup ID'ye göre ders bulunamadıysa, ders adına göre de kontrol et
					// (Bazı derslerin SecmeliGrupId'si yanlış olabilir)
					if (!grupDersleri.Any() || grupDersleri.Count == 1)
					{
						// Ders adına göre grup ID'sini tekrar belirle ve tüm dersleri bul
						var tumGrupDersleri = await _context.DersProgramlari
							.Where(d => d.IsSecmeli &&
							           d.Sinif == dersProgrami.Sinif &&
							           d.Bolum == dersProgrami.Bolum)
							.ToListAsync();
						
						// Her ders için grup ID'sini belirle ve aynı grup ID'ye sahip olanları bul
						var ayniGrupDersleri = new List<int>();
						foreach (var ders in tumGrupDersleri)
						{
							int? dersGrupId = ders.SecmeliGrupId;
							
							// Eğer SecmeliGrupId yoksa, ders adına göre belirle
							if (!dersGrupId.HasValue)
							{
								if (ders.Sinif == "3. Sınıf" && ders.Donem == 2)
								{
									if (ders.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
										dersGrupId = 1;
									else if (ders.DersAdi.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
										dersGrupId = 2;
									else if (ders.DersAdi.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
										dersGrupId = 3;
								}
								else if (ders.Sinif == "3. Sınıf" && ders.Donem == 1)
								{
									if (ders.DersAdi.Contains("Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
										dersGrupId = 1;
									else if (ders.DersAdi.Contains("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
										dersGrupId = 2;
									else if (ders.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
										dersGrupId = 3;
								}
								else if (ders.Sinif == "4. Sınıf")
								{
									var romaRakamiMatch = System.Text.RegularExpressions.Regex.Match(
										ders.DersAdi, 
										@"(XII|XI|X|IX|VIII|VII|VI|IV|III|II|I)");
									
									if (romaRakamiMatch.Success)
									{
										var romaRakami = romaRakamiMatch.Value;
										var numara = GetRomaRakamindanNumara(romaRakami);
										
										if (numara >= 7 && numara <= 9)
											dersGrupId = numara - 6;
										else if (numara >= 10 && numara <= 12)
											dersGrupId = numara - 9;
									}
								}
							}
							
							if (dersGrupId == secmeliGrupId)
							{
								ayniGrupDersleri.Add(ders.Id);
							}
						}
						
						if (ayniGrupDersleri.Any())
						{
							hedefDersProgramiIds = ayniGrupDersleri;
						}
						else if (grupDersleri.Any())
						{
							hedefDersProgramiIds = grupDersleri;
						}
					}
					else
					{
						hedefDersProgramiIds = grupDersleri;
					}
				}
			}

			int guncellenenSayisi = 0;
			int eklenenSayisi = 0;
			var guncellenenDersler = new List<string>();

			// Her hedef ders programı ID'si için sınav tarihini ekle/güncelle
			foreach (var hedefId in hedefDersProgramiIds)
			{
				var mevcutSinav = await _context.SinavTarihleri
					.FirstOrDefaultAsync(s => s.DersProgramiId == hedefId && s.SinavTipi == sinavTipi);

				if (mevcutSinav != null)
				{
					// Mevcut tarihi güncelle
					mevcutSinav.Tarih = tarih;
					mevcutSinav.Saat = saat;
					mevcutSinav.Salon = salon;
					mevcutSinav.Aciklama = aciklama;
					guncellenenSayisi++;
					
					// Güncellenen ders adını al
					var guncellenenDers = await _context.DersProgramlari.FindAsync(hedefId);
					if (guncellenenDers != null)
					{
						guncellenenDersler.Add(guncellenenDers.DersAdi);
					}
				}
				else
				{
					// Yeni tarih ekle
					var yeniSinavTarihi = new SinavTarihi
					{
						DersProgramiId = hedefId,
						SinavTipi = sinavTipi,
						Tarih = tarih,
						Saat = saat,
						Salon = salon,
						Aciklama = aciklama,
						OlusturmaTarihi = DateTime.UtcNow
					};

					_context.SinavTarihleri.Add(yeniSinavTarihi);
					eklenenSayisi++;
					
					// Eklenen ders adını al
					var eklenenDers = await _context.DersProgramlari.FindAsync(hedefId);
					if (eklenenDers != null)
					{
						guncellenenDersler.Add(eklenenDers.DersAdi);
					}
				}
			}

			await _context.SaveChangesAsync();
			
			// Başarı mesajı oluştur
			if (hedefDersProgramiIds.Count > 1)
			{
				TempData["Success"] = $"{dersProgrami.DersAdi} grubundaki {hedefDersProgramiIds.Count} ders için {sinavTipi} tarihi " +
					$"{(guncellenenSayisi > 0 ? "güncellendi" : "")}" +
					$"{(guncellenenSayisi > 0 && eklenenSayisi > 0 ? " ve " : "")}" +
					$"{(eklenenSayisi > 0 ? "eklendi" : "")}. " +
					$"Etkilenen dersler: {string.Join(", ", guncellenenDersler.Distinct().Take(5))}" +
					$"{(guncellenenDersler.Distinct().Count() > 5 ? $" ve {guncellenenDersler.Distinct().Count() - 5} ders daha" : "")}";
			}
			else
			{
				TempData["Success"] = $"{dersProgrami.DersAdi} dersinin {sinavTipi} tarihi " +
					$"{(guncellenenSayisi > 0 ? "güncellendi" : "eklendi")}.";
			}
			
			return RedirectToAction("SinavTarihleri");
		}

		[HttpGet]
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

	[HttpPost]
	[ValidateAntiForgeryToken]
	public async Task<IActionResult> SecmeliDersSinavTarihleriniDuzenle()
	{
		try
		{
			int duzenlenenSayisi = 0;
			
			// ÖNEMLİ: "Seçmeli Ders IV" gibi grup adlarına sahip dersler için özel mantık
			// Bu derslerin kendisi bir grup ders değil, sadece bir ders
			// Ama bu derslerin adına göre grup ID'sini bulup, aynı grup altındaki tüm dersler için tarih eklemeliyiz
			
			// Önce "Seçmeli Ders IV" gibi grup adlarına sahip dersler için sınav tarihi olan dersleri bul
			// ÖNEMLİ: Contains metodunu SQL'e çeviremediği için önce tüm seçmeli dersleri çekip memory'de filtreleme yapıyoruz
			var tumSecmeliDersler = await _context.DersProgramlari
				.Where(d => d.IsSecmeli)
				.ToListAsync();
			
			var grupAdiDersleri = tumSecmeliDersler
				.Where(d => d.DersAdi.Contains("Seçmeli Ders", StringComparison.OrdinalIgnoreCase) ||
				           d.DersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase))
				.ToList();
			
			// Bu dersler için sınav tarihlerini kontrol et
			foreach (var grupAdiDers in grupAdiDersleri)
			{
				var buDersSinavTarihleri = await _context.SinavTarihleri
					.Where(s => s.DersProgramiId == grupAdiDers.Id)
					.ToListAsync();
				
				if (buDersSinavTarihleri.Any())
				{
					// Bu dersin grup ID'sini belirle
					int? secmeliGrupId = grupAdiDers.SecmeliGrupId;
					
					// Eğer grup ID yoksa, ders adına göre belirle
					if (!secmeliGrupId.HasValue)
					{
						if (grupAdiDers.Sinif == "3. Sınıf" && grupAdiDers.Donem == 2)
						{
							if (grupAdiDers.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
								secmeliGrupId = 1;
							else if (grupAdiDers.DersAdi.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
								secmeliGrupId = 2;
							else if (grupAdiDers.DersAdi.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
								secmeliGrupId = 3;
						}
						else if (grupAdiDers.Sinif == "3. Sınıf" && grupAdiDers.Donem == 1)
						{
							if (grupAdiDers.DersAdi.Contains("Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
								secmeliGrupId = 1;
							else if (grupAdiDers.DersAdi.Contains("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
								secmeliGrupId = 2;
							else if (grupAdiDers.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
								secmeliGrupId = 3;
						}
						else if (grupAdiDers.Sinif == "4. Sınıf")
						{
							var romaRakamiMatch = System.Text.RegularExpressions.Regex.Match(
								grupAdiDers.DersAdi, 
								@"(XII|XI|X|IX|VIII|VII|VI|IV|III|II|I)");
							
							if (romaRakamiMatch.Success)
							{
								var romaRakami = romaRakamiMatch.Value;
								var numara = GetRomaRakamindanNumara(romaRakami);
								
								if (numara >= 7 && numara <= 9)
									secmeliGrupId = numara - 6;
								else if (numara >= 10 && numara <= 12)
									secmeliGrupId = numara - 9;
							}
						}
					}
					
					if (secmeliGrupId.HasValue)
					{
						// Aynı grup ID, sınıf ve bölüm'e sahip tüm dersleri bul
						// ÖNEMLİ: SecmeliGrupId'ye göre bul, ama eğer bulunamazsa ders adına göre de kontrol et
						var grupDersleri = await _context.DersProgramlari
							.Where(d => d.IsSecmeli && 
							           d.SecmeliGrupId == secmeliGrupId.Value &&
							           d.Sinif == grupAdiDers.Sinif &&
							           d.Bolum == grupAdiDers.Bolum)
							.ToListAsync();
						
						// Eğer SecmeliGrupId'ye göre ders bulunamadıysa, ders adına göre de kontrol et
						if (!grupDersleri.Any() || grupDersleri.Count == 1)
						{
							var tumSecmeliDerslerSinifBolum = await _context.DersProgramlari
								.Where(d => d.IsSecmeli &&
								           d.Sinif == grupAdiDers.Sinif &&
								           d.Bolum == grupAdiDers.Bolum)
								.ToListAsync();
							
							var ayniGrupDersleri = new List<DersProgrami>();
							foreach (var ders in tumSecmeliDerslerSinifBolum)
							{
								int? dersGrupId = ders.SecmeliGrupId;
								
								// Eğer SecmeliGrupId yoksa, ders adına göre belirle
								if (!dersGrupId.HasValue)
								{
									if (ders.Sinif == "3. Sınıf" && ders.Donem == 2)
									{
										if (ders.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
											dersGrupId = 1;
										else if (ders.DersAdi.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
											dersGrupId = 2;
										else if (ders.DersAdi.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
											dersGrupId = 3;
									}
									else if (ders.Sinif == "3. Sınıf" && ders.Donem == 1)
									{
										if (ders.DersAdi.Contains("Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
											dersGrupId = 1;
										else if (ders.DersAdi.Contains("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
											dersGrupId = 2;
										else if (ders.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
											dersGrupId = 3;
									}
									else if (ders.Sinif == "4. Sınıf")
									{
										var romaRakamiMatch = System.Text.RegularExpressions.Regex.Match(
											ders.DersAdi, 
											@"(XII|XI|X|IX|VIII|VII|VI|IV|III|II|I)");
										
										if (romaRakamiMatch.Success)
										{
											var romaRakami = romaRakamiMatch.Value;
											var numara = GetRomaRakamindanNumara(romaRakami);
											
											if (numara >= 7 && numara <= 9)
												dersGrupId = numara - 6;
											else if (numara >= 10 && numara <= 12)
												dersGrupId = numara - 9;
										}
									}
								}
								
								if (dersGrupId == secmeliGrupId)
								{
									ayniGrupDersleri.Add(ders);
								}
							}
							
							if (ayniGrupDersleri.Any())
							{
								grupDersleri = ayniGrupDersleri;
							}
						}
						
						// Her sınav tipi için, grup altındaki tüm derslere tarih ekle
						foreach (var sinav in buDersSinavTarihleri)
						{
							foreach (var ders in grupDersleri)
							{
								// Kendi dersini atla (zaten tarihi var)
								if (ders.Id == grupAdiDers.Id)
									continue;
								
								var mevcutTarih = await _context.SinavTarihleri
									.FirstOrDefaultAsync(s => s.DersProgramiId == ders.Id && s.SinavTipi == sinav.SinavTipi);
								
								if (mevcutTarih == null)
								{
									var yeniSinavTarihi = new SinavTarihi
									{
										DersProgramiId = ders.Id,
										SinavTipi = sinav.SinavTipi,
										Tarih = sinav.Tarih,
										Saat = sinav.Saat,
										Salon = sinav.Salon,
										Aciklama = sinav.Aciklama,
										OlusturmaTarihi = DateTime.UtcNow
									};
									
									_context.SinavTarihleri.Add(yeniSinavTarihi);
									duzenlenenSayisi++;
								}
							}
						}
					}
				}
			}
			
			// Ayrıca normal grup ID kontrolü de yap (grup adı dersleri olmayan durumlar için)
			var secmeliGrupIdleri = await _context.DersProgramlari
				.Where(d => d.IsSecmeli && d.SecmeliGrupId.HasValue)
				.Select(d => d.SecmeliGrupId.Value)
				.Distinct()
				.ToListAsync();
			
			foreach (var grupId in secmeliGrupIdleri)
			{
				var grupDersleri = await _context.DersProgramlari
					.Where(d => d.IsSecmeli && d.SecmeliGrupId == grupId)
					.ToListAsync();
				
				var grupDersIds = grupDersleri.Select(d => d.Id).ToList();
				var mevcutSinavTarihleri = await _context.SinavTarihleri
					.Where(s => grupDersIds.Contains(s.DersProgramiId))
					.ToListAsync();
				
				var sinavTipleri = mevcutSinavTarihleri.Select(s => s.SinavTipi).Distinct().ToList();
				
				foreach (var sinavTipi in sinavTipleri)
				{
					var tarihOlanDersler = mevcutSinavTarihleri
						.Where(s => s.SinavTipi == sinavTipi)
						.ToList();
					
					if (tarihOlanDersler.Any())
					{
						var ornekSinav = tarihOlanDersler.First();
						
						foreach (var ders in grupDersleri)
						{
							var mevcutTarih = await _context.SinavTarihleri
								.FirstOrDefaultAsync(s => s.DersProgramiId == ders.Id && s.SinavTipi == sinavTipi);
							
							if (mevcutTarih == null)
							{
								var yeniSinavTarihi = new SinavTarihi
								{
									DersProgramiId = ders.Id,
									SinavTipi = sinavTipi,
									Tarih = ornekSinav.Tarih,
									Saat = ornekSinav.Saat,
									Salon = ornekSinav.Salon,
									Aciklama = ornekSinav.Aciklama,
									OlusturmaTarihi = DateTime.UtcNow
								};
								
								_context.SinavTarihleri.Add(yeniSinavTarihi);
								duzenlenenSayisi++;
							}
						}
					}
				}
			}
			
			await _context.SaveChangesAsync();
			
			TempData["Success"] = $"Seçmeli ders grupları için {duzenlenenSayisi} sınav tarihi eklendi/güncellendi.";
		}
		catch (Exception ex)
		{
			TempData["Error"] = $"Seçmeli ders sınav tarihleri düzenlenirken bir hata oluştu: {ex.Message}";
		}
		
		return RedirectToAction("SinavTarihleri");
	}

	[HttpPost]
	[ValidateAntiForgeryToken]
	public async Task<IActionResult> SinavTarihleriTopluKaydet(Dictionary<string, SinavTarihiModel> sinavTarihleri)
	{
		try
		{
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();
			var kaydedilenSayisi = 0;
			var guncellenenSayisi = 0;
			var hataMesajlari = new List<string>();

			foreach (var kvp in sinavTarihleri)
			{
				// Key formatı: "dersAdi|sinif|bolum" veya "id"
				var key = kvp.Key;
				var model = kvp.Value;
				
				List<int> dersProgramiIds = new List<int>();
				var isSecmeliDers = false;
				string[]? parts = null; // DEBUG: parts'ı daha geniş scope'ta tanımla
				var dersAdi = "";
				var sinif = "";
				var bolum = "Bilgisayar Mühendisliği";
				
				// Eğer key bir sayı ise, direkt ID olarak kullan
				if (int.TryParse(key, out int tekId))
				{
					var dersProgrami = await _context.DersProgramlari.FindAsync(tekId);
					if (dersProgrami != null)
					{
						dersProgramiIds.Add(tekId);
					}
				}
				else
				{
					// Key formatı: "dersAdi|sinif|bolum"
					parts = key.Split('|');
					
					if (parts != null && parts.Length >= 2)
					{
						dersAdi = parts[0]?.Trim() ?? "";
						sinif = parts[1]?.Trim() ?? "";
						bolum = parts.Length > 2 ? (parts[2]?.Trim() ?? "Bilgisayar Mühendisliği") : "Bilgisayar Mühendisliği";
						
						// Seçmeli ders kontrolü
						isSecmeliDers = dersAdi.Contains("Seçmeli Ders", StringComparison.OrdinalIgnoreCase) || 
						                dersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase);
					}
					
					if (parts != null && parts.Length >= 2)
					{
						
						if (isSecmeliDers)
						{
							// Seçmeli dersler için: Seçmeli ders grubundaki TÜM dersleri bul
							// ÖNEMLİ: Veritabanında seçmeli dersler gerçek ders isimleriyle saklanıyor
							// (ör: "Makine Öğrenmesi", "Mobil Uygulama Geliştirme")
							// Bu yüzden grup ID'sini belirleyip o gruptaki tüm dersleri bulmalıyız
							
							// Seçmeli ders grubu ID'sini belirle (ders adına göre)
							int? secmeliGrupId = null;
							if (sinif == "3. Sınıf" && aktifDonem == 2)
							{
								// 3. sınıf Bahar: III, IV, Üniversite Seçmeli Ders II
								if (dersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
								{
									secmeliGrupId = 1;
								}
								else if (dersAdi.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
								{
									secmeliGrupId = 2;
								}
								else if (dersAdi.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
								{
									secmeliGrupId = 3;
								}
							}
							else if (sinif == "3. Sınıf" && aktifDonem == 1)
							{
								// 3. sınıf Güz: I, II, Üniversite Seçmeli Ders I
								// ÖNEMLİ: Daha uzun eşleşmeleri önce kontrol et (II, III, Üniversite I)
								if (dersAdi.Contains("Üniversite Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
								{
									secmeliGrupId = 3;
								}
								else if (dersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
								{
									secmeliGrupId = 3;
								}
								else if (dersAdi.Contains("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
								{
									secmeliGrupId = 2;
								}
								else if (dersAdi.Contains("Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
								{
									secmeliGrupId = 1;
								}
							}
							else if (sinif == "4. Sınıf")
							{
								// 4. sınıf için grup ID'sini ders adından çıkar
								// ÖNEMLİ: Dönem kontrolü YAPILMALI çünkü Güz ve Bahar farklı grup adlarına sahip
								// 4. Sınıf Güz: Seçmeli Ders V, VI, Üniversite Seçmeli Ders III -> grup ID: 1, 2, 3
								// 4. Sınıf Bahar: Seçmeli Ders VII, Fakülte Teknik Seçmeli Ders, Üniversite Seçmeli Ders IV -> grup ID: 1, 2, 3
								
								if (aktifDonem == 1) // Güz
								{
									if (dersAdi.Contains("Seçmeli Ders V", StringComparison.OrdinalIgnoreCase) && !dersAdi.Contains("VI"))
										secmeliGrupId = 1;
									else if (dersAdi.Contains("Seçmeli Ders VI", StringComparison.OrdinalIgnoreCase))
										secmeliGrupId = 2;
									else if (dersAdi.Contains("Üniversite Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
										secmeliGrupId = 3;
								}
								else if (aktifDonem == 2) // Bahar
								{
									if (dersAdi.Contains("Seçmeli Ders VII", StringComparison.OrdinalIgnoreCase) && !dersAdi.Contains("VIII") && !dersAdi.Contains("IX"))
										secmeliGrupId = 1;
									else if (dersAdi.Contains("Fakülte Teknik Seçmeli Ders", StringComparison.OrdinalIgnoreCase))
										secmeliGrupId = 2;
									else if (dersAdi.Contains("Üniversite Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
										secmeliGrupId = 3;
								}
							}
							
							// Seçmeli ders grubundaki tüm dersleri bul
							if (secmeliGrupId.HasValue)
							{
								// ÖNEMLİ: Dönem kontrolü YAPILMALI çünkü aynı grup ID farklı dönemlerde farklı derslere ait olabilir
								var secmeliDerslerTum = await _context.DersProgramlari
									.Where(d => d.Sinif == sinif && 
									           d.Bolum == bolum &&
									           d.IsSecmeli == true &&
									           d.SecmeliGrupId == secmeliGrupId.Value &&
									           d.Donem == aktifDonem) // Dönem kontrolü eklendi
									.ToListAsync();
								
								// Eğer SecmeliGrupId'ye göre ders bulunamadıysa, ders adına göre de kontrol et
								// (Bazı derslerin SecmeliGrupId'si yanlış olabilir veya null olabilir)
								// ÖNEMLİ: "Seçmeli Ders II" gibi grup adlarına sahip derslerin kendilerini de kontrol et
								if (!secmeliDerslerTum.Any() || secmeliDerslerTum.Count == 1)
								{
									// Önce grup adına sahip dersin kendisini bul (ör: "Seçmeli Ders II")
									var grupAdiDers = await _context.DersProgramlari
										.Where(d => d.Sinif == sinif && 
										           d.Bolum == bolum &&
										           d.IsSecmeli == true &&
										           d.Donem == aktifDonem &&
										           d.DersAdi != null &&
										           d.DersAdi.Trim().Equals(dersAdi.Trim(), StringComparison.OrdinalIgnoreCase))
										.FirstOrDefaultAsync();
									
									if (grupAdiDers != null)
									{
										// Grup adına sahip dersin SecmeliGrupId'sini kontrol et
										if (grupAdiDers.SecmeliGrupId.HasValue && grupAdiDers.SecmeliGrupId.Value == secmeliGrupId.Value)
										{
											// Aynı grup ID'ye sahip tüm dersleri bul
											secmeliDerslerTum = await _context.DersProgramlari
												.Where(d => d.Sinif == sinif && 
												           d.Bolum == bolum &&
												           d.IsSecmeli == true &&
												           d.Donem == aktifDonem &&
												           d.SecmeliGrupId == secmeliGrupId.Value)
												.ToListAsync();
										}
										else
										{
											// SecmeliGrupId yoksa veya yanlışsa, grup adına sahip dersi ekle
											secmeliDerslerTum = new List<DersProgrami> { grupAdiDers };
										}
									}
									
									// Hala ders bulunamadıysa, tüm seçmeli dersleri al ve her birinin grup ID'sini belirle
								if (!secmeliDerslerTum.Any() || secmeliDerslerTum.Count == 1)
								{
									// Tüm seçmeli dersleri al ve her birinin grup ID'sini belirle
										// ÖNEMLİ: Dönem kontrolü YAPILMALI
									var tumSecmeliDersler = await _context.DersProgramlari
										.Where(d => d.Sinif == sinif && 
										           d.Bolum == bolum &&
											           d.IsSecmeli == true &&
											           d.Donem == aktifDonem) // Dönem kontrolü eklendi
										.ToListAsync();
									
									var ayniGrupDersleri = new List<DersProgrami>();
									foreach (var ders in tumSecmeliDersler)
									{
										int? dersGrupId = ders.SecmeliGrupId;
										
										// Eğer SecmeliGrupId yoksa, ders adına göre belirle
										if (!dersGrupId.HasValue)
										{
											if (sinif == "3. Sınıf" && aktifDonem == 2)
											{
												if (ders.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
													dersGrupId = 1;
												else if (ders.DersAdi.Contains("Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
													dersGrupId = 2;
												else if (ders.DersAdi.Contains("Üniversite Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
													dersGrupId = 3;
											}
											else if (sinif == "3. Sınıf" && aktifDonem == 1)
											{
												if (ders.DersAdi.Contains("Seçmeli Ders I", StringComparison.OrdinalIgnoreCase))
													dersGrupId = 1;
												else if (ders.DersAdi.Contains("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
													dersGrupId = 2;
												else if (ders.DersAdi.Contains("Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
													dersGrupId = 3;
											}
											else if (sinif == "4. Sınıf")
											{
													// 4. Sınıf Güz: Seçmeli Ders V, VI, Üniversite Seçmeli Ders III -> grup ID: 1, 2, 3
													// 4. Sınıf Bahar: Seçmeli Ders VII, Fakülte Teknik Seçmeli Ders, Üniversite Seçmeli Ders IV -> grup ID: 1, 2, 3
													if (aktifDonem == 1) // Güz
													{
														if (ders.DersAdi.Contains("Seçmeli Ders V", StringComparison.OrdinalIgnoreCase) && !ders.DersAdi.Contains("VI"))
															dersGrupId = 1;
														else if (ders.DersAdi.Contains("Seçmeli Ders VI", StringComparison.OrdinalIgnoreCase))
															dersGrupId = 2;
														else if (ders.DersAdi.Contains("Üniversite Seçmeli Ders III", StringComparison.OrdinalIgnoreCase))
															dersGrupId = 3;
													}
													else if (aktifDonem == 2) // Bahar
													{
														if (ders.DersAdi.Contains("Seçmeli Ders VII", StringComparison.OrdinalIgnoreCase) && !ders.DersAdi.Contains("VIII") && !ders.DersAdi.Contains("IX"))
															dersGrupId = 1;
														else if (ders.DersAdi.Contains("Fakülte Teknik Seçmeli Ders", StringComparison.OrdinalIgnoreCase))
															dersGrupId = 2;
														else if (ders.DersAdi.Contains("Üniversite Seçmeli Ders IV", StringComparison.OrdinalIgnoreCase))
															dersGrupId = 3;
													}
											}
										}
										
										if (dersGrupId == secmeliGrupId)
										{
											ayniGrupDersleri.Add(ders);
										}
									}
									
									if (ayniGrupDersleri.Any())
									{
										secmeliDerslerTum = ayniGrupDersleri;
										}
									}
								}
								
								dersProgramiIds = secmeliDerslerTum.Select(d => d.Id).ToList();
								
								// ÖNEMLİ: Eğer hala ders bulunamadıysa, grup adına sahip dersin kendisini de ekle
								// (ör: "Seçmeli Ders II" dersinin kendisi veritabanında grup adı olarak kayıtlı olabilir)
								if (!dersProgramiIds.Any() && secmeliGrupId.HasValue)
								{
									var grupAdiDers = await _context.DersProgramlari
										.Where(d => d.Sinif == sinif && 
										           d.Bolum == bolum &&
										           d.IsSecmeli == true &&
										           d.Donem == aktifDonem &&
										           d.DersAdi != null &&
										           d.DersAdi.Trim().Equals(dersAdi.Trim(), StringComparison.OrdinalIgnoreCase))
										.FirstOrDefaultAsync();
									
									if (grupAdiDers != null)
									{
										dersProgramiIds.Add(grupAdiDers.Id);
									}
								}
							}
							else
							{
								// SecmeliGrupId belirlenemediyse, grup adına sahip dersin kendisini bul
								var grupAdiDers = await _context.DersProgramlari
									.Where(d => d.Sinif == sinif && 
									           d.Bolum == bolum &&
									           d.IsSecmeli == true &&
									           d.Donem == aktifDonem &&
									           d.DersAdi != null &&
									           d.DersAdi.Trim().Equals(dersAdi.Trim(), StringComparison.OrdinalIgnoreCase))
									.FirstOrDefaultAsync();
								
								if (grupAdiDers != null)
								{
									dersProgramiIds.Add(grupAdiDers.Id);
								}
							}
						}
						else
						{
							// Normal dersler için: Önce aktif dönemle ara
							var dersProgramlari = await _context.DersProgramlari
								.Where(d => (d.DersAdi != null ? d.DersAdi.Trim() : "") == dersAdi && 
								           (d.Sinif != null ? d.Sinif.Trim() : "") == sinif && 
								           (d.Bolum != null ? d.Bolum.Trim() : "") == bolum &&
								           d.Donem == aktifDonem)
								.ToListAsync();
							
							// Eğer aktif dönemle bulunamadıysa, dönem kontrolü yapmadan ara
							if (!dersProgramlari.Any())
							{
								dersProgramlari = await _context.DersProgramlari
									.Where(d => (d.DersAdi != null ? d.DersAdi.Trim() : "") == dersAdi && 
									           (d.Sinif != null ? d.Sinif.Trim() : "") == sinif && 
									           (d.Bolum != null ? d.Bolum.Trim() : "") == bolum)
									.ToListAsync();
							}
							
							dersProgramiIds = dersProgramlari.Select(d => d.Id).ToList();
						}
					}
				}

				// Ders programı bulunamadıysa log tut ve devam et (diğer dersleri kaydetmeye devam et)
				if (!dersProgramiIds.Any())
				{
					// Hata mesajı için log tut
					var hataDetay = $"Ders programı bulunamadı: {key}";
					hataMesajlari.Add(hataDetay);
					continue;
				}

				// Her ders programı ID'si için sınav tarihlerini işle
				foreach (var dersProgramiId in dersProgramiIds)
				{
					// Vize tarihi
					if (model.VizeTarih.HasValue)
					{
						var mevcutVize = await _context.SinavTarihleri
							.FirstOrDefaultAsync(s => s.DersProgramiId == dersProgramiId && s.SinavTipi == "Vize");
						
						if (mevcutVize != null)
						{
							mevcutVize.Tarih = model.VizeTarih.Value;
							mevcutVize.Saat = model.VizeSaat;
							mevcutVize.Salon = model.VizeSalon;
							mevcutVize.Aciklama = model.VizeAciklama;
							guncellenenSayisi++;
						}
						else
						{
							_context.SinavTarihleri.Add(new SinavTarihi
							{
								DersProgramiId = dersProgramiId,
								SinavTipi = "Vize",
								Tarih = model.VizeTarih.Value,
								Saat = model.VizeSaat,
								Salon = model.VizeSalon,
								Aciklama = model.VizeAciklama,
								OlusturmaTarihi = DateTime.UtcNow
							});
							kaydedilenSayisi++;
						}
					}
					else
					{
						// Tarih boşsa mevcut vize tarihini sil
						var mevcutVize = await _context.SinavTarihleri
							.FirstOrDefaultAsync(s => s.DersProgramiId == dersProgramiId && s.SinavTipi == "Vize");
						if (mevcutVize != null)
						{
							_context.SinavTarihleri.Remove(mevcutVize);
						}
					}

					// Final tarihi
					if (model.FinalTarih.HasValue)
					{
						var mevcutFinal = await _context.SinavTarihleri
							.FirstOrDefaultAsync(s => s.DersProgramiId == dersProgramiId && s.SinavTipi == "Final");
						
						if (mevcutFinal != null)
						{
							mevcutFinal.Tarih = model.FinalTarih.Value;
							mevcutFinal.Saat = model.FinalSaat;
							mevcutFinal.Salon = model.FinalSalon;
							mevcutFinal.Aciklama = model.FinalAciklama;
							guncellenenSayisi++;
						}
						else
						{
							_context.SinavTarihleri.Add(new SinavTarihi
							{
								DersProgramiId = dersProgramiId,
								SinavTipi = "Final",
								Tarih = model.FinalTarih.Value,
								Saat = model.FinalSaat,
								Salon = model.FinalSalon,
								Aciklama = model.FinalAciklama,
								OlusturmaTarihi = DateTime.UtcNow
							});
							kaydedilenSayisi++;
						}
					}
					else
					{
						// Tarih boşsa mevcut final tarihini sil
						var mevcutFinal = await _context.SinavTarihleri
							.FirstOrDefaultAsync(s => s.DersProgramiId == dersProgramiId && s.SinavTipi == "Final");
						if (mevcutFinal != null)
						{
							_context.SinavTarihleri.Remove(mevcutFinal);
						}
					}

					// Bütünleme tarihi
					if (model.ButTarih.HasValue)
					{
						var mevcutBut = await _context.SinavTarihleri
							.FirstOrDefaultAsync(s => s.DersProgramiId == dersProgramiId && s.SinavTipi == "Büt");
						
						if (mevcutBut != null)
						{
							mevcutBut.Tarih = model.ButTarih.Value;
							mevcutBut.Saat = model.ButSaat;
							mevcutBut.Salon = model.ButSalon;
							mevcutBut.Aciklama = model.ButAciklama;
							guncellenenSayisi++;
						}
						else
						{
							_context.SinavTarihleri.Add(new SinavTarihi
							{
								DersProgramiId = dersProgramiId,
								SinavTipi = "Büt",
								Tarih = model.ButTarih.Value,
								Saat = model.ButSaat,
								Salon = model.ButSalon,
								Aciklama = model.ButAciklama,
								OlusturmaTarihi = DateTime.UtcNow
							});
							kaydedilenSayisi++;
						}
					}
					else
					{
						// Tarih boşsa mevcut bütünleme tarihini sil
						var mevcutBut = await _context.SinavTarihleri
							.FirstOrDefaultAsync(s => s.DersProgramiId == dersProgramiId && s.SinavTipi == "Büt");
						if (mevcutBut != null)
						{
							_context.SinavTarihleri.Remove(mevcutBut);
						}
					}
				}
			}

			await _context.SaveChangesAsync();
			
			// Hata mesajlarını kontrol et
			if (hataMesajlari.Any())
			{
				TempData["Warning"] = $"Toplam {kaydedilenSayisi} yeni sınav tarihi eklendi, {guncellenenSayisi} sınav tarihi güncellendi. Ancak bazı dersler için ders programı bulunamadı: {string.Join(", ", hataMesajlari.Take(5))}" + (hataMesajlari.Count > 5 ? $" ve {hataMesajlari.Count - 5} ders daha..." : "");
			}
			else
			{
				TempData["Success"] = $"Toplam {kaydedilenSayisi} yeni sınav tarihi eklendi, {guncellenenSayisi} sınav tarihi güncellendi.";
			}
		}
		catch (Exception ex)
		{
			TempData["Error"] = $"Sınav tarihleri kaydedilirken bir hata oluştu: {ex.Message}";
		}

		return RedirectToAction("SinavTarihleri");
	}

	public class SinavTarihiModel
	{
		public DateTime? VizeTarih { get; set; }
		public string? VizeSaat { get; set; }
		public string? VizeSalon { get; set; }
		public string? VizeAciklama { get; set; }
		public DateTime? FinalTarih { get; set; }
		public string? FinalSaat { get; set; }
		public string? FinalSalon { get; set; }
		public string? FinalAciklama { get; set; }
		public DateTime? ButTarih { get; set; }
		public string? ButSaat { get; set; }
		public string? ButSalon { get; set; }
		public string? ButAciklama { get; set; }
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
					new MufredatDersi { DersAdi = "Üniversite Seçmeli Ders I", Kredi = 3 },
					// 6. Yarıyıl (Bahar) - Zorunlu
					new MufredatDersi { DersAdi = "Algoritmaların Tasarımı ve Analizi", Kredi = 5 },
					new MufredatDersi { DersAdi = "Bilgisayar Ağları", Kredi = 6 },
					new MufredatDersi { DersAdi = "Paralel Programlamaya Giriş", Kredi = 5 },
					new MufredatDersi { DersAdi = "Kontrol Sistemleri", Kredi = 5 },
					// 6. Yarıyıl (Bahar) - Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Ders III", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders IV", Kredi = 3 },
					new MufredatDersi { DersAdi = "Üniversite Seçmeli Ders II", Kredi = 3 }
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
					new MufredatDersi { DersAdi = "Seçmeli Ders V", Kredi = 3 },
					new MufredatDersi { DersAdi = "Seçmeli Ders VI", Kredi = 3 },
					new MufredatDersi { DersAdi = "Üniversite Seçmeli Ders III", Kredi = 3 },
					// 8. Yarıyıl (Bahar) - Zorunlu/Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Tasarım II", Kredi = 6 },
					new MufredatDersi { DersAdi = "Staj", Kredi = 6 },
					new MufredatDersi { DersAdi = "Bilgisayar Müh. Lab", Kredi = 3 },
					new MufredatDersi { DersAdi = "Bilgisayar Müh. Uygulamaları", Kredi = 6 },
					// 8. Yarıyıl (Bahar) - Seçmeli
					new MufredatDersi { DersAdi = "Seçmeli Ders VII", Kredi = 3 },
					new MufredatDersi { DersAdi = "Fakülte Teknik Seçmeli Ders", Kredi = 3 },
					new MufredatDersi { DersAdi = "Üniversite Seçmeli Ders IV", Kredi = 3 }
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
					
					// HATA DÜZELTME: Üniversite Seçmeli Ders III (III=3) normalde Tek olduğu için Güz (1) olmalı,
					// ancak helper metod hatalı hesaplıyor olabilir. Manuel olarak düzeltiyoruz.
					if (ders.DersAdi == "Üniversite Seçmeli Ders III")
					{
						mufredatDonem = 1; // Güz
					}
					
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
			
			// Veritabanındaki derslerin durumunu kontrol et (hangi dersler veritabanında var)
			// ÖNEMLİ: Regex kullanımı için önce verileri belleğe çek, sonra filtrele
			var tumDerslerDbRaw = await _context.DersProgramlari.ToListAsync();
			var tumDerslerDb = tumDerslerDbRaw
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
				.ToList();
			
			// Her sınıf için veritabanındaki dersleri kontrol et
			var veritabaniDersDurumu = new Dictionary<string, HashSet<string>>();
			foreach (var sinifKvp in filtrelenmisMufredat)
			{
				var sinif = sinifKvp.Key;
				var sinifDersleri = sinifKvp.Value;
				var dersSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				
				foreach (var ders in sinifDersleri)
				{
					// Veritabanında bu ders var mı kontrol et
					var dbDers = tumDerslerDb.FirstOrDefault(d => 
						d.Sinif == sinif && 
						d.DersAdi.Equals(ders.DersAdi, StringComparison.OrdinalIgnoreCase));
					
					if (dbDers != null)
					{
						dersSet.Add(ders.DersAdi);
					}
				}
				
				veritabaniDersDurumu[sinif] = dersSet;
			}
			
			ViewBag.Mufredat = filtrelenmisMufredat;
			ViewBag.VeritabaniDersDurumu = veritabaniDersDurumu; // Hangi dersler veritabanında var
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
				// Seçmeli ders numaralarını belirle ve isimleri oluştur
				// 3. Sınıf Güz: Seçmeli I, II, Üniversite Seçmeli I
				// 3. Sınıf Bahar: Seçmeli III, IV, Üniversite Seçmeli II
				// 4. Sınıf Güz: Seçmeli V, VI, Üniversite Seçmeli III (veya VII, VIII, IX - müfredata göre)
				// 4. Sınıf Bahar: Seçmeli VII, Teknik, Üniversite IV
				
				for (int i = 0; i < secmeliDersIsimleri.Count; i++)
				{
					var grup = secmeliDersIsimleri[i];
					string secmeliDersAdi = "";

					if (sinifNumarasi == 3)
					{
						if (aktifDonem == 1) // Güz
						{
							if (i == 0) secmeliDersAdi = "Seçmeli Ders I";
							else if (i == 1) secmeliDersAdi = "Seçmeli Ders II";
							else secmeliDersAdi = "Üniversite Seçmeli Ders I";
						}
						else // Bahar
						{
							// Grup 0 (Makine/Mobil) -> Seçmeli Ders IV (User expectation)
							// Grup 1 (Bulut/Testi) -> Seçmeli Ders III
							// Grup 2 (Veri/Web) -> Üniversite Seçmeli Ders II
							
							if (i == 0) secmeliDersAdi = "Seçmeli Ders IV";
							else if (i == 1) secmeliDersAdi = "Seçmeli Ders III";
							else secmeliDersAdi = "Üniversite Seçmeli Ders II";
						}
					}
					else if (sinifNumarasi == 4)
					{
						int baseNum = aktifDonem == 1 ? 5 : 7; // Güz: V, VI | Bahar: VII...
						// Güz Mevcut Kod: V, VI, Uni.Sec.III
						if (aktifDonem == 1)
						{
							if (i == 0) secmeliDersAdi = "Seçmeli Ders V";
							else if (i == 1) secmeliDersAdi = "Seçmeli Ders VI";
							else secmeliDersAdi = "Üniversite Seçmeli Ders III";
						}
						else // Bahar: VII, Teknik, Uni.Sec.IV
						{
							if (i == 0) secmeliDersAdi = "Seçmeli Ders VII";
							else if (i == 1) secmeliDersAdi = "Fakülte Teknik Seçmeli Ders";
							else secmeliDersAdi = "Üniversite Seçmeli Ders IV";
						}
					}
					
					if (!string.IsNullOrEmpty(secmeliDersAdi))
					{
						secmeliDersSecenekleri[secmeliDersAdi] = grup;
					}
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
			
			// --- DERS LİSTESİ HAZIRLAMA (Index metoduyla birebir aynı olmalı) ---
			
			// Dummy dersleri sil
			await DeleteDummyDerslerAsync();

			// Müfredat derslerini al
			var mufredatDersleri = GetMufredatDersleri();
			var krediHaritasi = DefaultKrediHaritasi();
			
			var tumDerslerDbRaw = await _context.DersProgramlari.ToListAsync();
			var tumDerslerFiltered = tumDerslerDbRaw
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")) &&
				           !Regex.IsMatch(d.DersAdi, @"^\d+\.\s*Sınıf\s+Ders\s+\d+-\d+", RegexOptions.IgnoreCase))
				.ToList();

			var mufredatDersleriList = new List<DersProgrami>();
			foreach (var sinifKvp in mufredatDersleri)
			{
				var sinif = sinifKvp.Key;
				var sinifNumarasi = ParseSinif(sinif);
				foreach (var dersAdi in sinifKvp.Value)
				{
					var mufredatDonem = GetDonemFromDersAdi(dersAdi, sinifNumarasi);
					if (mufredatDonem != aktifDonem) continue;

					var kredi = krediHaritasi.ContainsKey(sinif) && krediHaritasi[sinif].ContainsKey(dersAdi)
						? krediHaritasi[sinif][dersAdi] : 0;
					if (kredi == 0) continue;

					var isSecmeli = (dersAdi.Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) || 
					                 dersAdi.Contains("Üniversite Seçmeli", StringComparison.OrdinalIgnoreCase)) &&
					                !dersAdi.Contains("Seçmeli Tasarım", StringComparison.OrdinalIgnoreCase);

					var dersAdiTrimmed = dersAdi?.Trim() ?? "";
					var dbDers = tumDerslerFiltered.FirstOrDefault(d => 
						d.Sinif == sinif && (d.DersAdi?.Trim() ?? "").Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase));

					if (dbDers != null)
					{
						dbDers.Kredi = kredi;
						dbDers.IsSecmeli = isSecmeli;
						mufredatDersleriList.Add(dbDers);
					}
					else
					{
						mufredatDersleriList.Add(new DersProgrami
						{
							Id = 0, DersAdi = dersAdi, Sinif = sinif, Bolum = "Bilgisayar Mühendisliği",
							Donem = aktifDonem, Kredi = kredi, IsSecmeli = isSecmeli, Kontenjan = isSecmeli ? 50 : 0
						});
					}
				}
			}

			var tanimliSecmeliDersIsimleri = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var sinif in new[] { "3. Sınıf", "4. Sınıf" })
			{
				foreach (var donem in new[] { 1, 2 })
				{
					var secmeliDersIsimleri = GetSecmeliDersIsimleri(sinif, donem);
					foreach (var grup in secmeliDersIsimleri)
					{
						foreach (var dersAdi in grup) { tanimliSecmeliDersIsimleri.Add(dersAdi); }
					}
				}
			}

			var secmeliDerslerDb = await _context.DersProgramlari
				.Where(d => d.IsSecmeli && (d.Sinif == "3. Sınıf" || d.Sinif == "4. Sınıf") && tanimliSecmeliDersIsimleri.Contains(d.DersAdi))
				.ToListAsync();
			
			var aktifSecmeliDersler = secmeliDerslerDb.Where(d => d.Donem == aktifDonem).ToList();
			var secmeliDersGruplariDb = aktifSecmeliDersler
				.Where(d => d.SecmeliGrupId.HasValue)
				.GroupBy(d => new { d.Sinif, d.SecmeliGrupId })
				.ToList();
			
			var dersHazirlikListesi = new List<object>();
			foreach (var ders in mufredatDersleriList)
			{
				if (ders.IsSecmeli) continue;
				dersHazirlikListesi.Add(new { DersAdi = ders.DersAdi, Sinif = ders.Sinif, IsSecmeli = false });
			}

			foreach (var grup in secmeliDersGruplariDb)
			{
				var sinif = grup.Key.Sinif;
				var grupId = grup.Key.SecmeliGrupId.Value;
				var grupDersleri = grup.ToList();
				if (grupDersleri.Count != 2) continue;

				var sinifNumarasi = ParseSinif(sinif);
				string secmeliDersGrubuAdi = "";
				if (sinifNumarasi == 3)
				{
					if (aktifDonem == 1) secmeliDersGrubuAdi = $"Seçmeli Ders {GetSecmeliDersRomaNumarasi(grupId)}";
					else {
						if (grupId == 1) secmeliDersGrubuAdi = "Seçmeli Ders III";
						else if (grupId == 2) secmeliDersGrubuAdi = "Seçmeli Ders IV";
						else if (grupId == 3) secmeliDersGrubuAdi = "Üniversite Seçmeli Ders II";
					}
				}
				else if (sinifNumarasi == 4)
				{
					if (aktifDonem == 1) {
						if (grupId == 1) secmeliDersGrubuAdi = "Seçmeli Ders V";
						else if (grupId == 2) secmeliDersGrubuAdi = "Seçmeli Ders VI";
						else if (grupId == 3) secmeliDersGrubuAdi = "Üniversite Seçmeli Ders III";
					}
					else {
						if (grupId == 1) secmeliDersGrubuAdi = "Seçmeli Ders VII";
						else if (grupId == 2) secmeliDersGrubuAdi = "Fakülte Teknik Seçmeli Ders";
						else if (grupId == 3) secmeliDersGrubuAdi = "Üniversite Seçmeli Ders IV";
					}
				}

				dersHazirlikListesi.Add(new { 
					GrupAdi = secmeliDersGrubuAdi, 
					AltDersler = grupDersleri.Select(d => d.DersAdi).ToList(),
					Sinif = sinif,
					IsSecmeli = true
				});
			}

			
			var aktifDonemDersleriResult = dersHazirlikListesi
				.GroupBy(d => ((dynamic)d).Sinif)
				.ToDictionary(g => (string)g.Key, g => g.ToList());

			ViewBag.AktifDonemDersleri = aktifDonemDersleriResult;
			// --- DERS LİSTESİ HAZIRLAMA SONU ---
			
			// Tüm öğrencileri getir (Mezun olmayanlar)
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			// Mezun olmayanları filtrele
			var ogrenciList = ogrenciler.Where(o => !o.Mezun).OrderBy(o => o.Email).ToList();
			
			// Tüm öğretmenleri getir
			var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
			var ogretmenList = ogretmenler.OrderBy(o => o.Email).ToList();

			// Öğretmenlerin derslerini getir
			var tumOgretmenDersleri = await _context.DersProgramlari
				.Where(d => ogretmenList.Select(o => o.Id).Contains(d.OgretmenId))
				.ToListAsync();

			var ogretmenDersleri = new List<DersProgrami>();

			foreach (var ogretmen in ogretmenList)
			{
				foreach (var ders in tumOgretmenDersleri.Where(d => d.OgretmenId == ogretmen.Id))
				{
					if (ders.Donem == aktifDonem) ogretmenDersleri.Add(ders);
				}
			}

			// Aktif dönemdeki tüm ders kayıtlarını çek (Çapraz kontrolü için)
			var tumAktifKayitlar = await _context.OgrenciDersKayitlari
				.Include(k => k.DersProgrami)
				.Where(k => k.AkademikYil == aktifYil && k.Donem == aktifDonem)
				.ToListAsync();

			var ogrenciAGNOLari = new Dictionary<string, (double GenelAGNO, Dictionary<(int Yil, int Donem), double> DonemAGNOLari)>();
			var ogrenciDonemTekrarDurumlari = new Dictionary<string, bool>();
			var ogrenciSinifTekrariBilgileri = new Dictionary<string, (bool SinifTekrariYapiyor, int? SinifTekrariYili, string? OncekiSinif)>();
			var ogrenciCaprazDurumu = new Dictionary<string, bool>(); // Çapraza kalma durumu
			
			// Mezun olan öğrencileri listeden çıkarmak için geçici liste
			var yeniMezunlar = new List<ApplicationUser>();

			foreach (var ogrenci in ogrenciList.ToList()) // ToList ile kopyası üzerinde dönüyoruz çünkü liste değişebilir
			{
				var genelAGNO = (double)(ogrenci.Ortalama ?? 0);
				// Dönem bazında AGNO'ları veritabanından getir
				var donemAGNOLari = await _context.OgrenciDonemAGNOLari
					.Where(a => a.StudentId == ogrenci.Id)
					.ToDictionaryAsync(a => (a.AkademikYil, a.Donem), a => (double)a.AGNO);
				ogrenciAGNOLari[ogrenci.Id] = (genelAGNO, donemAGNOLari);

				// MEZUNİYET KONTROLÜ (Sadece 4. Sınıf ise)
				if (ogrenci.Sinif == "4. Sınıf" && genelAGNO >= 2.00)
				{
					var mezunOlduMu = await CheckAndSetMezuniyetAsync(ogrenci);
					if (mezunOlduMu)
					{
						// Öğrenci mezun oldu, listeden çıkarılmalı ve diğer hesaplamalar (sınıf tekrarı vs) atlanmalı
						yeniMezunlar.Add(ogrenci);
						continue;
					}
				}
				
				// Dönem tekrarı durumunu kontrol et (Veritabanındaki AkademikDurum alanını kullan)
				var donemTekrarGerekli = ogrenci.AkademikDurum == "SinifTekrari" || ogrenci.AkademikDurum == "Capraz";
				ogrenciDonemTekrarDurumlari[ogrenci.Id] = donemTekrarGerekli;
				
				// Sınıf tekrarı bilgilerini hesapla
				bool sinifTekrariYapiyor = false;
				int? sinifTekrariYili = null;
				string? oncekiSinif = null;
				
				if (donemTekrarGerekli)
				{
					// Sınıf tekrarı yapan öğrenci için bilgileri belirle
					sinifTekrariYapiyor = true;
					sinifTekrariYili = aktifYil;
					
					// Eski sınıfını hesapla
					var mevcutSinifNumarasi = ParseSinif(ogrenci.Sinif);
					if (mevcutSinifNumarasi > 1)
					{
						oncekiSinif = $"{mevcutSinifNumarasi - 1}. Sınıf";
					}
					else
					{
						oncekiSinif = "1. Sınıf";
					}
					
					// Eğer sınıf tekrarı yapıyorsa, öğrencinin sınıfını bir önceki sınıfa güncelle
					if (!string.IsNullOrEmpty(oncekiSinif))
					{
						if (ogrenci.Sinif != oncekiSinif)
						{
							ogrenci.Sinif = oncekiSinif;
							await _userManager.UpdateAsync(ogrenci);
						}
					}
				}
				
				ogrenciSinifTekrariBilgileri[ogrenci.Id] = (sinifTekrariYapiyor, sinifTekrariYili, oncekiSinif);
				
				// Çapraza kalma durumu (Veritabanındaki AkademikDurum alanını kullan)
				var isCapraz = ogrenci.AkademikDurum == "Capraz";
				ogrenciCaprazDurumu[ogrenci.Id] = isCapraz;

				// Veritabanında güncelle
				if (ogrenci.DönemTekrarıGerekiyor != donemTekrarGerekli)
				{
					ogrenci.DönemTekrarıGerekiyor = donemTekrarGerekli;
					await _userManager.UpdateAsync(ogrenci);
				}
			}

			// Yeni mezunları listeden çıkar
			if (yeniMezunlar.Any())
			{
				ogrenciList = ogrenciList.Except(yeniMezunlar).ToList();
			}

			ViewBag.Ogrenciler = ogrenciList;
			ViewBag.Ogretmenler = ogretmenList;
			ViewBag.OgretmenDersleri = ogretmenDersleri;
			ViewBag.OgrenciAGNOLari = ogrenciAGNOLari;
			ViewBag.OgrenciDonemTekrarDurumlari = ogrenciDonemTekrarDurumlari;
			ViewBag.OgrenciSinifTekrariBilgileri = ogrenciSinifTekrariBilgileri;
			ViewBag.OgrenciCaprazDurumu = ogrenciCaprazDurumu;
			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
			
			// Atanmış dersleri listeye ekle (Mükerrer atama kontrolü için)
			var atanmisDersler = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var ders in tumDerslerFiltered)
			{
				if (ders.Donem == aktifDonem && !string.IsNullOrEmpty(ders.OgretmenId))
				{
					atanmisDersler.Add(ders.DersAdi);
				}
			}
			ViewBag.AtanmisDersler = atanmisDersler;

			// Sadece müfredat panelindeki dersleri göster
			var mufredatDersAdlari = mufredatDersleri.Values
				.SelectMany(d => d)
				.Distinct()
				.OrderBy(d => d)
				.ToList();

			ViewBag.Dersler = mufredatDersAdlari;
			
			// Eksik AGNO verilerini kontrol et
			var eksikAgnoVarMi = false;
			foreach (var ogrenci in ogrenciList)
			{
				if (!ogrenciAGNOLari.ContainsKey(ogrenci.Id) || ogrenciAGNOLari[ogrenci.Id].DonemAGNOLari.Count == 0)
				{
					// Kaydı olup AGNO'su olmayan var mı?
					var kaydiVar = await _context.OgrenciDersKayitlari.AnyAsync(k => k.StudentId == ogrenci.Id);
					if (kaydiVar)
					{
						eksikAgnoVarMi = true;
						break;
					}
				}
			}
			ViewBag.EksikAgnoVarMi = eksikAgnoVarMi;

			return View();
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> RecalculateAGNOs()
		{
			// Tüm öğrencileri getir
			var ogrenciler = await _context.Users.ToListAsync(); // Tüm kullanıcılar üzerinden gidelim
			
			int guncellenenSayisi = 0;

			foreach (var ogrenci in ogrenciler)
			{
				// Öğrencinin tüm ders kayıtlarını getir
				var kayitlar = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == ogrenci.Id)
					.ToListAsync();
				
				if (!kayitlar.Any()) continue;

				// Dönemlere göre grupla
				var donemGruplari = kayitlar
					.GroupBy(k => new { k.AkademikYil, k.Donem })
					.ToList();

				foreach (var grup in donemGruplari)
				{
					var akademikYil = grup.Key.AkademikYil;
					var donem = grup.Key.Donem;
					
					// AGNO hesapla
					double toplamPuan = 0;
					double toplamKredi = 0;
					
					foreach (var kayit in grup)
					{
						if (string.IsNullOrEmpty(kayit.HarfNotu)) continue;
						
						var puan = HarfNotuToPuan(kayit.HarfNotu);
						if (puan.HasValue)
						{
							toplamPuan += puan.Value * kayit.Kredi;
							toplamKredi += kayit.Kredi;
						}
					}
					
					if (toplamKredi > 0)
					{
						var agno = (decimal)(toplamPuan / toplamKredi);
						
						// Veritabanında güncelle veya ekle
						var mevcutKayit = await _context.OgrenciDonemAGNOLari
							.FirstOrDefaultAsync(a => a.StudentId == ogrenci.Id && a.AkademikYil == akademikYil && a.Donem == donem);
						
						if (mevcutKayit != null)
						{
							if (mevcutKayit.AGNO != agno)
							{
								mevcutKayit.AGNO = agno;
								_context.OgrenciDonemAGNOLari.Update(mevcutKayit);
								guncellenenSayisi++;
							}
						}
						else
						{
							var yeniKayit = new OgrenciDonemAGNO
							{
								StudentId = ogrenci.Id,
								AkademikYil = akademikYil,
								Donem = donem,
								AGNO = agno
							};
							_context.OgrenciDonemAGNOLari.Add(yeniKayit);
							guncellenenSayisi++;
						}
					}
				}
			}

			if (guncellenenSayisi > 0)
			{
				await _context.SaveChangesAsync();
				TempData["Success"] = $"{guncellenenSayisi} adet dönem AGNO kaydı güncellendi/oluşturuldu.";
			}
			else
			{
				TempData["Success"] = "AGNO verileri zaten güncel.";
			}

			// Akademik Durumları Kontrol Et ve Güncelle (Trigger'a güvenmek yerine kod tarafında garantiye alalım)
			foreach (var ogrenci in ogrenciler)
			{
				var sonIkiDonem = await _context.OgrenciDonemAGNOLari
					.Where(a => a.StudentId == ogrenci.Id)
					.OrderByDescending(a => a.AkademikYil)
					.ThenByDescending(a => a.Donem)
					.Take(2)
					.ToListAsync();

				if (sonIkiDonem.Count == 2)
				{
					var sonAGNO = sonIkiDonem[0].AGNO;
					var oncekiAGNO = sonIkiDonem[1].AGNO;
					var sonYil = sonIkiDonem[0].AkademikYil;
					var oncekiYil = sonIkiDonem[1].AkademikYil;

					string yeniDurum = "Normal";

					// İki dönem üst üste 2.00'ın altındaysa
					if (sonAGNO < 2.00m && oncekiAGNO < 2.00m)
					{
						if (sonYil == oncekiYil)
						{
							yeniDurum = "SinifTekrari";
						}
						else
						{
							yeniDurum = "Capraz";
						}
					}

					if (ogrenci.AkademikDurum != yeniDurum)
					{
						ogrenci.AkademikDurum = yeniDurum;
						// Dönem Tekrarı gerekliliğini de senkronize et
						ogrenci.DönemTekrarıGerekiyor = (yeniDurum != "Normal");
						_context.Users.Update(ogrenci);
					}
				}
			}
			await _context.SaveChangesAsync();

			return RedirectToAction("Kullanicilar");
		}

		private async Task<bool> CheckAndSetMezuniyetAsync(ApplicationUser ogrenci)
		{
			// 1. Genel AGNO kontrolü (En az 2.00 olmalı)
			var genelAGNO = (double)(ogrenci.Ortalama ?? 0);
			if (genelAGNO < 2.00) return false;

			// 2. Müfredat kontrolü: Tüm zorunlu dersleri almış ve geçmiş olmalı
			var mufredatDersleri = GetMufredatDersleri(); // Tüm müfredat
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == ogrenci.Id)
				.ToListAsync();

			var kayitMap = await GetKayitMapForStudent(ogrenci.Id); // Öğrencinin aldığı benzersiz dersler

			// Tüm sınıflardaki (1, 2, 3, 4) zorunlu dersleri kontrol et
			foreach (var sinifKvp in mufredatDersleri)
			{
				foreach (var dersAdi in sinifKvp.Value)
				{
					// Seçmeli dersleri atla (Ders adı "Seçmeli" veya "Üniversite Seçmeli" içeriyorsa)
					// Ancak "Seçmeli Tasarım" dersleri zorunludur!
					var isZorunlu = !dersAdi.Contains("Seçmeli", StringComparison.OrdinalIgnoreCase) || 
					                 dersAdi.Contains("Seçmeli Tasarım", StringComparison.OrdinalIgnoreCase);

					if (!isZorunlu) continue;

					// Bu zorunlu dersi almış mı?
					// Ders ismine göre eşleşme ara (birebir veya trimlenmiş)
					var dersKaydiVarMi = kayitMap.Keys.Any(k => k.DersAdi.Trim().Equals(dersAdi.Trim(), StringComparison.OrdinalIgnoreCase));
					
					if (!dersKaydiVarMi)
					{
						// Zorunlu ders eksik -> Mezun Olamaz
						return false;
					}

					// Ders alınmış, peki başarılı mı?
					// AGNO >= 2.00 olduğu için sadece FF, DZ, GR (Girmedi) başarısız sayılır.
					// CC, DD, DC vs. geçer nottur.
					var dersKaydi = kayitMap.FirstOrDefault(k => k.Key.DersAdi.Trim().Equals(dersAdi.Trim(), StringComparison.OrdinalIgnoreCase));
					var harfNotu = dersKaydi.Value.Kayit.HarfNotu;

					if (string.IsNullOrEmpty(harfNotu) || harfNotu == "FF" || harfNotu == "-" || harfNotu == "DZ" || harfNotu == "GR" || harfNotu == "M" || harfNotu == "G")
					{
						// Ders başarısız veya notlandırılmamış -> Mezun Olamaz
						return false;
					}
				}
			}

			// 3. Seçmeli ders kredisi kontrolü yapılabilir ama şimdilik "zorunlu derslerin tamamı + AGNO 2.00" yeterli varsayıyoruz.
			// İleride buraya toplam kredi kontrolü eklenebilir.

			// Tüm kontrolleri geçti -> MEZUN!
			ogrenci.Mezun = true;
			ogrenci.Sinif = "Mezun"; // UI'da görünmesi için
			ogrenci.MezuniyetTarihi = DateTime.Now;
			await _userManager.UpdateAsync(ogrenci);
			
			return true;
		}

		private async Task<Dictionary<(string DersAdi, int AkademikYil, int Donem), (OgrenciDersKaydi Kayit, DersProgrami Ders)>> GetKayitMapForStudent(string studentId)
		{
				var tumKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == studentId)
					.ToListAsync();

				if (!tumKayitlar.Any()) return new Dictionary<(string, int, int), (OgrenciDersKaydi, DersProgrami)>();

				var tumDersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
				var tumDersProgramlari = await _context.DersProgramlari
					.Where(d => tumDersProgramiIds.Contains(d.Id))
					.ToListAsync();
				var tumDersProgramlariDict = tumDersProgramlari.ToDictionary(d => d.Id, d => d);

				var kayitMap = new Dictionary<(string DersAdi, int AkademikYil, int Donem), (OgrenciDersKaydi Kayit, DersProgrami Ders)>();
				
				var gruplanmisKayitlar = tumKayitlar
					.Where(k => tumDersProgramlariDict.ContainsKey(k.DersProgramiId))
					.GroupBy(k => tumDersProgramlariDict[k.DersProgramiId].DersAdi.Trim()) // Ders adına göre grupla (tüm tekrarlar)
					.ToList();

				// Her ders için en başarılı kaydı (veya en son) alalım
				// Mezuniyet kontrolü için "En son geçer notu var mı?" önemli.
				foreach (var grup in gruplanmisKayitlar)
				{
					// En yüksek harf notunu bulma mantığı basitleştirilmiş:
					// Geçer notu olan herhangi bir kayıt varsa onu al, yoksa en sonuncuyu al.
					var gecerNotluKayit = grup
						.OrderByDescending(k => HarfNotuToPuan(k.HarfNotu) ?? -1) // En yüksek not
						.FirstOrDefault();
					
					if (gecerNotluKayit != null)
					{
						var ders = tumDersProgramlariDict[gecerNotluKayit.DersProgramiId];
						kayitMap[(grup.Key, gecerNotluKayit.AkademikYil, gecerNotluKayit.Donem)] = (gecerNotluKayit, ders);
					}
				}
				
				return kayitMap;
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
		public Task<IActionResult> OgretmenSinifGuncelle(string userId, string sinif)
		{
			// Bu metod artık kullanılmıyor - öğretmenler belirli bir sınıfa bağlı değil
			// Admin ders seçiyor, sınıf bilgisi ders adından otomatik belirleniyor
			TempData["Error"] = "Bu işlem artık kullanılmamaktadır. Lütfen ders atama işlemini kullanın.";
			IActionResult result = RedirectToAction("Kullanicilar");
			return Task.FromResult(result);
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

			// 1. Durum: Ders zaten bu öğretmende mi?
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

			// 2. Durum: Ders başka bir öğretmende mi? (TRANSFER SENARYOSU)
			var baskaOgretmenDersi = await _context.DersProgramlari
				.FirstOrDefaultAsync(d => d.DersAdi == dersAdi && 
				                          d.Bolum == sabitBolum && 
				                          d.Donem == dersDonem &&
				                          d.OgretmenId != ogretmenId);

			if (baskaOgretmenDersi != null)
			{
				// Transfer işlemi başlat
				var eskiOgretmen = await _userManager.FindByIdAsync(baskaOgretmenDersi.OgretmenId);
				var eskiOgretmenAdi = eskiOgretmen != null ? $"{eskiOgretmen.Ad} {eskiOgretmen.Soyad}" : "Diğer Öğretmen";

				// Geçmiş kayıt kontrolü: Bu dersten not almış (geçmiş/kalmış) öğrenci var mı?
				var gecmisKayitVarMi = await _context.OgrenciDersKayitlari
					.AnyAsync(k => k.DersProgramiId == baskaOgretmenDersi.Id && 
					              (!string.IsNullOrEmpty(k.HarfNotu) || k.Durum == "Gecti" || k.Durum == "Kaldi"));

				if (!gecmisKayitVarMi)
				{
					// Basit Transfer: Hiç not verilmemiş, direkt hocayı değiştir
					baskaOgretmenDersi.OgretmenId = ogretmenId;
					await _context.SaveChangesAsync();
					TempData["Success"] = $"Ders {eskiOgretmenAdi}'den transfer edildi.";
					return RedirectToAction("Kullanicilar");
				}
				else
				{
					// Karmaşık Transfer: Geçmiş kayıtlar korunmalı, aktif öğrenciler taşınmalı
					
					// A. Yeni dersi oluştur (Yeni Hoca)
					var transferDers = new DersProgrami
					{
						OgretmenId = ogretmenId,
						DersAdi = dersAdi,
						Bolum = sabitBolum,
						Sinif = dersSinifi,
						Donem = dersDonem,
						Kredi = kredi,
						IsSecmeli = isSecmeli,
						Gun = "", // Program sonra ayarlanır
						Saat = "",
						Kontenjan = baskaOgretmenDersi.Kontenjan
					};
					_context.DersProgramlari.Add(transferDers);
					await _context.SaveChangesAsync(); // ID oluşsun diye kaydet

					// B. Aktif öğrencileri (Notu olmayanları) bul ve taşı
					var aktifKayitlar = await _context.OgrenciDersKayitlari
						.Where(k => k.DersProgramiId == baskaOgretmenDersi.Id && 
						            string.IsNullOrEmpty(k.HarfNotu) && 
						            k.Durum != "Gecti" && 
						            k.Durum != "Kaldi")
						.ToListAsync();

					if (aktifKayitlar.Any())
					{
						foreach (var kayit in aktifKayitlar)
						{
							kayit.DersProgramiId = transferDers.Id;
						}
						// Güncellemeleri kaydet
						await _context.SaveChangesAsync();
					}

					// C. Eski dersi arşivle (Listelerde görünmemesi için Dönem'i 0 yapıyoruz)
					// Not: Model'de Range(1,2) olsa da EF Core veritabanına yazarken bunu kontrol etmez, 
					// Controller validasyonunda takılır sadece. Burada direkt atıyoruz.
					baskaOgretmenDersi.Donem = 0; 
					
					// İsteğe bağlı: Adını da değiştirebiliriz ama Dönem=0 yeterli olmalı (Listeleme Donem==AktifDonem bakıyor)
					// baskaOgretmenDersi.DersAdi += " (Arşiv)"; 
					
					await _context.SaveChangesAsync();

					TempData["Success"] = $"Ders {eskiOgretmenAdi}'den transfer edildi. {aktifKayitlar.Count} öğrenci yeni hocaya taşındı. Geçmiş kayıtlar eski hocada arşivlendi.";
					return RedirectToAction("Kullanicilar");
				}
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

			var dersAdiTrimmed = dersAdi.Trim();
			var mufredatDersleri = GetMufredatDersleri();
			
			// Önce müfredattaki standart derslerde ara
			foreach (var sinifKvp in mufredatDersleri)
			{
				if (sinifKvp.Value.Any(d => d.Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase)))
				{
					return sinifKvp.Key;
				}
			}

			// Bulunamadıysa seçmeli ders listelerinde ara (3. ve 4. sınıf)
			foreach (var sinif in new[] { "3. Sınıf", "4. Sınıf" })
			{
				foreach (var donem in new[] { 1, 2 })
				{
					var secmeliDersGruplari = GetSecmeliDersIsimleri(sinif, donem);
					foreach (var grup in secmeliDersGruplari)
					{
						if (grup.Any(d => d.Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase)))
						{
							return sinif;
						}
					}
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
		public Task<IActionResult> OgretmenlereVarsayilanSinifAta()
		{
			// Bu metod artık kullanılmıyor - öğretmenler belirli bir sınıfa bağlı değil
			// Admin ders seçiyor, sınıf bilgisi ders adından otomatik belirleniyor
			TempData["Error"] = "Bu işlem artık kullanılmamaktadır. Lütfen ders atama işlemini kullanın.";
			IActionResult result = RedirectToAction("Kullanicilar");
			return Task.FromResult(result);
		}

		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgretmenDersSil(int dersProgramiId)
		{
			var dersProgrami = await _context.DersProgramlari.FindAsync(dersProgramiId);
			if (dersProgrami != null)
			{
				try 
				{
					// Aynı öğretmen ve ders adına sahip tüm kayıtları bul
					var silinecekDersler = await _context.DersProgramlari
						.Where(d => d.OgretmenId == dersProgrami.OgretmenId && d.DersAdi == dersProgrami.DersAdi)
						.ToListAsync();

					var silinecekDersIds = silinecekDersler.Select(d => d.Id).ToList();

					// 1. Önce bu derslere ait öğrenci kayıtlarını sil
					var ogrenciKayitlari = await _context.OgrenciDersKayitlari
						.Where(k => silinecekDersIds.Contains(k.DersProgramiId))
						.ToListAsync();
					
					if (ogrenciKayitlari.Any())
					{
						_context.OgrenciDersKayitlari.RemoveRange(ogrenciKayitlari);
						await _context.SaveChangesAsync(); // HATA OLMAMASI İÇİN ILISKILERI ÖNCE SIL
					}

					// 2. Bu derslere ait sınav tarihlerini sil
					var sinavTarihleri = await _context.SinavTarihleri
						.Where(s => silinecekDersIds.Contains(s.DersProgramiId))
						.ToListAsync();
					
					if (sinavTarihleri.Any())
					{
						_context.SinavTarihleri.RemoveRange(sinavTarihleri);
						await _context.SaveChangesAsync(); // Sınavları da önce sil
					}

					// 3. Dersleri sil
					_context.DersProgramlari.RemoveRange(silinecekDersler);
					await _context.SaveChangesAsync(); // En son dersi sil
					
					TempData["Success"] = "Ders ve ilgili tüm öğrenci kayıtları başarıyla silindi.";
				}
				catch (DbUpdateException dbEx)
				{
					// Veritabanı kısıtlamaları veya trigger hataları
					var errorMessage = dbEx.InnerException?.Message ?? dbEx.Message;
					if (errorMessage.Contains("TRG_PreventRequiredCourseModification"))
					{
						TempData["Error"] = "Ders silinemedi: Bu derse ait öğrenci kayıtları 'Zorunlu Ders Koruma' kuralı (Trigger) nedeniyle silinemiyor. Lütfen önce sistem yöneticisi ile görüşün.";
					}
					else if (errorMessage.Contains("REFERENCE constraint"))
					{
						TempData["Error"] = "Ders silinemedi: Derse bağlı başka veriler (Notlar, Devamsızlık vb.) silinmesine engel oluyor.";
					}
					else
					{
						TempData["Error"] = $"Veritabanı hatası: {errorMessage}";
					}
				}
				catch (Exception ex)
				{
					TempData["Error"] = $"Ders silinirken beklenmeyen hata oluştu: {ex.Message}";
				}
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

		// Anlık Ders Kayıtları (Detaylı Görünüm)
		public async Task<IActionResult> AnlikDersKayitlari()
		{
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			
			var model = new List<AnlikDersKayitViewModel>();

			foreach (var ogrenci in ogrenciler)
			{
				// Öğrencinin kayıtlı olduğu tüm dersleri getir
				var tumKayitliDersler = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == ogrenci.Id && k.AkademikYil == aktifYil && k.Donem == aktifDonem)
					.Include(k => k.DersProgrami)
					.ToListAsync();
				
				// Aynı ders adına sahip kayıtları grupla ve en son kayıt tarihine sahip olanı seç
				// Öncelik: 1) Not girilmiş kayıt (VizeNot veya FinalNot dolu), 2) En son kayıt tarihi, 3) En yüksek ID
				var kayitliDersler = tumKayitliDersler
					.Where(k => k.DersProgrami != null)
					.GroupBy(k => k.DersProgrami.DersAdi) // Ders adına göre grupla
					.Select(g => g
						.OrderByDescending(k => (k.VizeNot.HasValue || k.FinalNot.HasValue) ? 1 : 0) // Önce not girilmiş kayıtlar
						.ThenByDescending(k => k.KayitTarihi) // Sonra en son kayıt tarihi
						.ThenByDescending(k => k.Id) // Son olarak en yüksek ID
						.First())
					.ToList();
				
				// FF ders kontrolü - Öğrencinin geçmemiş FF dersi var mı?
				var alttanDersler = await GetAlttanDerslerForAdmin(ogrenci.Id, aktifYil, aktifDonem);
				var ffDersiVarMi = alttanDersler.Any();
				
				// AGNO ve sınıf kontrolü
				var agno = (double)(ogrenci.Ortalama ?? 0);
				var sinifNumarasi = ogrenci.Sinif == "1. Sınıf" ? 1 : ogrenci.Sinif == "2. Sınıf" ? 2 : ogrenci.Sinif == "3. Sınıf" ? 3 : 4;
				
				// Üstten ders alabilir mi? (AGNO >= 2.50 VE FF dersi yok VE 1. sınıf değil)
				var usttenDersAlabilir = sinifNumarasi > 1 && agno >= 2.50 && !ffDersiVarMi;
				
				var ogrenciModel = new AnlikDersKayitViewModel
				{
					Ogrenci = ogrenci,
					AlttanDersler = alttanDersler,
					UsttenDersler = usttenDersAlabilir ? await GetUsttenDerslerForAdmin(ogrenci.Sinif, activeDonem: aktifDonem) : new List<DersProgrami>(),
					SinifDersleri = await GetSinifDersleriForAdmin(ogrenci.Sinif, activeDonem: aktifDonem),
					KayitliDersler = kayitliDersler,
					Agno = agno,
					UsttenDersAlabilir = usttenDersAlabilir
				};
				
				model.Add(ogrenciModel);
			}

			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem == 1 ? "Güz" : "Bahar";
			
			return View(model);
		}

		// Admin için Alttan Dersleri Getir
		private async Task<List<OgrenciDersKaydi>> GetAlttanDerslerForAdmin(string studentId, int aktifYil, int aktifDonem)
		{
			// Tüm FF kayıtlarını getir
			var tumFFKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && k.HarfNotu == "FF")
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ToListAsync();
			
			// Bu dönem alttan alınan dersleri getir (IsAlttan = true)
			var buDonemAlttanDersler = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonem && 
				           k.IsAlttan == true)
				.Include(k => k.DersProgrami)
				.ToListAsync();
			
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && k.HarfNotu != "FF")
				.ToListAsync();

			var gecerliFFKayitlari = new List<OgrenciDersKaydi>();
			var dersProgramiIds = tumFFKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersler = await _context.DersProgramlari.Where(d => dersProgramiIds.Contains(d.Id)).ToListAsync();
			var adminDersMap = dersler.ToDictionary(d => d.Id, d => d);

			// Geçilen derslerin map'i
			var tumKayitDersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var tumKayitDersler = await _context.DersProgramlari.Where(d => tumKayitDersProgramiIds.Contains(d.Id)).ToListAsync();
			var tumKayitDersMap = tumKayitDersler.ToDictionary(d => d.Id, d => d);

			// FF kayıtlarını işle
			foreach (var ffKayit in tumFFKayitlari)
			{
				if (!adminDersMap.ContainsKey(ffKayit.DersProgramiId)) continue;
				
				var ffDers = adminDersMap[ffKayit.DersProgramiId];
				
				// ÖNEMLİ: Sadece aktif dönemde açık olan dersleri göster
				// Yani sistem Güz dönemindeyse, sadece Güz döneminde açık olan alttan dersleri göster
				if (ffDers.Donem != aktifDonem)
					continue;
				
				// Bu ders için sonradan geçilmiş bir kayıt var mı kontrol et
				var sonradanGecilmisMi = tumKayitlar.Any(k => 
				{
					if (!tumKayitDersMap.ContainsKey(k.DersProgramiId)) return false;
					var ders = tumKayitDersMap[k.DersProgramiId];
					return ders.DersAdi == ffDers.DersAdi; // ID yerine isim kontrolü çünkü ders ID'si değişmiş olabilir
				});
				
				// Bu ders bu dönem zaten alttan alınmış mı kontrol et (tekrar göstermemek için)
				var buDonemAlttanAlinmisMi = buDonemAlttanDersler.Any(k => 
					k.DersProgrami != null && k.DersProgrami.DersAdi == ffDers.DersAdi);
				
				if (!sonradanGecilmisMi && !buDonemAlttanAlinmisMi)
				{
					ffKayit.DersProgrami = ffDers; // DersProgrami'ni doldur
					gecerliFFKayitlari.Add(ffKayit);
				}
			}

			// Bu dönem alttan alınan dersleri ekle
			foreach (var alttanKayit in buDonemAlttanDersler)
			{
				if (alttanKayit.DersProgrami != null)
				{
					// Ders adına göre zaten eklenmiş mi kontrol et (FF kayıtlarından)
					var zatenEklenmisMi = gecerliFFKayitlari.Any(k => 
						k.DersProgrami != null && k.DersProgrami.DersAdi == alttanKayit.DersProgrami.DersAdi);
					
					if (!zatenEklenmisMi)
					{
						gecerliFFKayitlari.Add(alttanKayit);
					}
				}
			}

			return gecerliFFKayitlari;
		}

		// Admin için Üstten Alınabilecek Dersleri Getir (Bulunduğu dönemin bir üst sınıfındaki o döneme ait BÜTÜN dersler)
		private async Task<List<DersProgrami>> GetUsttenDerslerForAdmin(string sinif, int activeDonem)
		{
			if (string.IsNullOrEmpty(sinif)) return new List<DersProgrami>();
			
			string ustSinif = "";
			if (sinif == "1. Sınıf") ustSinif = "2. Sınıf";
			else if (sinif == "2. Sınıf") ustSinif = "3. Sınıf";
			else if (sinif == "3. Sınıf") ustSinif = "4. Sınıf";
			else return new List<DersProgrami>(); // 4. sınıfın üstü yok

			// Üst sınıfın o dönemdeki TÜM derslerini getir
			var dersler = await _context.DersProgramlari
				.Where(d => d.Sinif == ustSinif && d.Donem == activeDonem)
				.ToListAsync();
				
			return dersler;
		}

		private async Task<List<DersProgrami>> GetSinifDersleriForAdmin(string sinif, int activeDonem)
		{
			if (string.IsNullOrEmpty(sinif)) return new List<DersProgrami>();

			return await _context.DersProgramlari
				.Where(d => d.Sinif == sinif && d.Donem == activeDonem)
				.ToListAsync();
		}

	public class AnlikDersKayitViewModel
	{
		public ApplicationUser Ogrenci { get; set; }
		public List<OgrenciDersKaydi> AlttanDersler { get; set; }
		public List<DersProgrami> UsttenDersler { get; set; }
		public List<DersProgrami> SinifDersleri { get; set; }
		public List<OgrenciDersKaydi> KayitliDersler { get; set; }
		public double Agno { get; set; }
		public bool UsttenDersAlabilir { get; set; }
	}


		// 1. ve 2. sınıf derslerini otomatik ekle (eksik olanları)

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


		// Tek bir öğrenciyi sistemden tamamen sil - Veritabanındaki TÜM kayıtları siler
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

				// Öğrenciyi tamamen sil (tüm veritabanı kayıtları dahil)
				await SilOgrenciTamamenAsync(ogrenci);

				TempData["Success"] = $"Öğrenci {ogrenciEmail} ve veritabanındaki TÜM kayıtları (ders kayıtları, AGNO kayıtları, Identity kayıtları) başarıyla silindi.";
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

		// Öğrenciyi tamamen sil (yardımcı metod) - Veritabanındaki TÜM kayıtları siler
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

			// 3. Ogrenciler tablosundan sil (varsa)
			try
			{
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM Ogrenciler WHERE UserId = '{ogrenciId}'");
			}
			catch (Exception)
			{
				// Tablo yoksa veya kayıt yoksa sessizce devam et
			}

			// 4. Identity tablolarından TAMAMEN sil (Türkçe tablo adları)
			// Claims, roles, logins, tokens dahil HER ŞEYİ siler
			try
			{
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM KullaniciTalepleri WHERE UserId = '{ogrenciId}'");
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM KullaniciGirisleri WHERE UserId = '{ogrenciId}'");
				await _context.Database.ExecuteSqlRawAsync($"DELETE FROM KullaniciRolleri WHERE UserId = '{ogrenciId}'");
			}
			catch (Exception)
			{
				// Tablolar yoksa sessizce devam et
			}

			// 5. Son olarak kullanıcıyı Identity'den TAMAMEN sil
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

			// ÖNEMLİ: "Seçmeli Ders II" Güz döneminde, "Üniversite Seçmeli Ders II" Bahar döneminde
			// Bu kontrol "II" kontrolünden önce yapılmalı
			if (dersAdiTrimmed.Equals("Seçmeli Ders II", StringComparison.OrdinalIgnoreCase))
				return 1; // Güz
			
			// "II" ile biten dersler Bahar dönemi (önce "II" kontrolü, sonra "I" kontrolü)
			if (dersAdiTrimmed.EndsWith("II", StringComparison.OrdinalIgnoreCase))
				return 2; // Bahar

			// Özel durumlar: Bazı dersler sadece belirli dönemlerde olabilir
			// ÖNEMLİ: 3. sınıf Bahar dersleri kontrolü "I" kontrolünden ÖNCE yapılmalı
			// Çünkü "Algoritmaların Tasarımı ve Analizi" ve "Kontrol Sistemleri" "i" ile bitiyor
			if (sinifNumarasi == 3)
			{
				// 3. sınıf Bahar dersleri (6. Yarıyıl) - ÖNCE kontrol et
				var baharDersleri3Sinif = new[] { 
					"Algoritmaların Tasarımı ve Analizi", 
					"Bilgisayar Ağları", 
					"Paralel Programlamaya Giriş", 
					"Kontrol Sistemleri", 
					"Seçmeli Ders III", 
					"Seçmeli Ders IV", 
					"Üniversite Seçmeli Ders II", 
					"Seçmeli Ders 3", 
					"Seçmeli Ders 4", 
					"Üniversite Seçmeli Ders 2" 
				};
				if (baharDersleri3Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase)))
					return 2; // Bahar
				
				// 3. sınıf Güz dersleri (5. Yarıyıl)
				var guzDersleri3Sinif = new[] { 
					"İşletim Sistemleri", 
					"Yazılım Mühendisliği", 
					"Mikrodenetleyiciler", 
					"Veri Tabanı Yönetim Sistemleri", 
					"Seçmeli Ders I", 
					"Seçmeli Ders II", 
					"Üniversite Seçmeli Ders I", 
					"Seçmeli Ders 1", 
					"Seçmeli Ders 2", 
					"Üniversite Seçmeli Ders 1" 
				};
				if (guzDersleri3Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase)))
					return 1; // Güz
			}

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

			// 4. sınıf Bahar dersleri (8. Yarıyıl) - ÖNCE KONTROL EDİLMELİ
			var baharDersleri4Sinif = new[] { "Seçmeli Tasarım II", "Staj", "Bilgisayar Müh. Lab", "Bilgisayar Müh. Uygulamaları", "Seçmeli Ders VII", "Fakülte Teknik Seçmeli Ders", "Üniversite Seçmeli Ders IV", "Seçmeli Ders 7", "Üniversite Seçmeli Ders 4" };
			if (sinifNumarasi == 4 && baharDersleri4Sinif.Any(d => dersAdiTrimmed.Equals(d, StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.Contains(d, StringComparison.OrdinalIgnoreCase)))
				return 2; // Bahar

			// Seçmeli ders kontrolü (Spesifik seçmeli ders isimleri için) - GENEL KURALLARDAN ÖNCE
			if (sinifNumarasi == 3 || sinifNumarasi == 4)
			{
				var sinifStr = $"{sinifNumarasi}. Sınıf";
				
				// Önce Bahar dönemini kontrol et
				var baharGruplari = GetSecmeliDersIsimleri(sinifStr, 2);
				foreach (var grup in baharGruplari)
				{
					if (grup.Any(d => d.Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase)))
						return 2;
				}

				// Sonra Güz dönemini kontrol et
				var guzGruplari = GetSecmeliDersIsimleri(sinifStr, 1);
				foreach (var grup in guzGruplari)
				{
					if (grup.Any(d => d.Equals(dersAdiTrimmed, StringComparison.OrdinalIgnoreCase)))
						return 1;
				}
			}

			// "I" ile biten dersler Güz dönemi (3. sınıf Bahar dersleri kontrolünden SONRA)
			// Kelime sonundaki i ile karışmaması için boşluklu kontrol yap veya tam eşleşme ara
			if (dersAdiTrimmed.EndsWith(" I", StringComparison.OrdinalIgnoreCase) || dersAdiTrimmed.EndsWith("-I", StringComparison.OrdinalIgnoreCase))
				return 1; // Güz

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

	private int GetRomaRakamindanNumara(string romaRakami)
	{
		return romaRakami switch
		{
			"I" => 1,
			"II" => 2,
			"III" => 3,
			"IV" => 4,
			"V" => 5,
			"VI" => 6,
			"VII" => 7,
			"VIII" => 8,
			"IX" => 9,
			"X" => 10,
			"XI" => 11,
			"XII" => 12,
			_ => 0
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



		// Raporlar Ana Sayfası
		public IActionResult Raporlar()
		{
			return View();
		}

		// Öğrenci Raporu
		public async Task<IActionResult> OgrenciRaporu()
		{
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			
			var ogrenciRaporlari = new List<object>();
			
			foreach (var ogrenci in ogrenciler.OrderBy(o => o.Sinif).ThenBy(o => o.Soyad).ThenBy(o => o.Ad))
			{
				// Öğrencinin aldığı ders sayısını hesapla
				var dersSayisi = await _context.OgrenciDersKayitlari
					.Where(k => k.StudentId == ogrenci.Id)
					.Select(k => k.DersProgramiId)
					.Distinct()
					.CountAsync();

				ogrenciRaporlari.Add(new
				{
					StudentId = ogrenci.Id,
					AdSoyad = $"{ogrenci.Ad ?? ""} {ogrenci.Soyad ?? ""}".Trim(),
					DersSayisi = dersSayisi,
					Ortalama = ogrenci.Ortalama
				});
			}

			ViewBag.OgrenciRaporlari = ogrenciRaporlari;
			return View();
		}

		// Öğrenci Transkript Detay
		public async Task<IActionResult> OgrenciTranskriptDetay(string studentId)
		{
			if (string.IsNullOrEmpty(studentId))
			{
				TempData["Error"] = "Öğrenci bulunamadı.";
				return RedirectToAction("OgrenciRaporu");
			}

			var ogrenci = await _userManager.FindByIdAsync(studentId);
			if (ogrenci == null)
			{
				TempData["Error"] = "Öğrenci bulunamadı.";
				return RedirectToAction("OgrenciRaporu");
			}

			// Öğrencinin tüm ders kayıtlarını getir
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId)
				.ToListAsync();

			// Ders programı bilgilerini getir
			var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Her dönem için (1-8) ders listesi oluştur
			var donemDersleri = new Dictionary<int, List<object>>();
			for (int donem = 1; donem <= 8; donem++)
			{
				donemDersleri[donem] = new List<object>();
			}

			// Dönem numarasını hesaplama fonksiyonu
			int HesaplaDonemNumarasi(string sinif, int donem)
			{
				var sinifNumarasi = 1;
				if (!string.IsNullOrEmpty(sinif))
				{
					var parts = sinif.Split('.');
					if (parts.Length > 0 && int.TryParse(parts[0].Trim(), out var num))
					{
						sinifNumarasi = num;
					}
				}
				return (sinifNumarasi - 1) * 2 + donem;
			}

			// ÖNEMLİ: Aynı ders adı için sadece en son/geçerli kaydı al (transkriptte tekrar olmaması için)
			// Öncelik: 1) Harf notu olan kayıtlar, 2) En yüksek harf notu (geçer notlar), 3) En son kayıt tarihi
			var ogrenciSonKayitlari = tumKayitlar
				.Where(k => dersMap.ContainsKey(k.DersProgramiId))
				.GroupBy(k => dersMap[k.DersProgramiId].DersAdi.Trim()) // Ders adına göre grupla (tüm tekrarlar)
				.Select(g => {
					// Her ders için en iyi kaydı seç
					// Önce harf notu olanları filtrele
					var harfNotluKayitlar = g.Where(k => !string.IsNullOrEmpty(k.HarfNotu) && 
					                                     k.HarfNotu != "-" && 
					                                     k.HarfNotu != "M" && 
					                                     k.HarfNotu != "G").ToList();
					
					if (harfNotluKayitlar.Any())
					{
						// Harf notu olanlar arasından en yüksek notu al (geçer notlar öncelikli)
						// Harf notu sıralaması: AA > BA > BB > CB > CC > DC > DD > FD > FF
						var harfNotuSiralama = new Dictionary<string, int>
						{
							{ "AA", 9 }, { "BA", 8 }, { "BB", 7 }, { "CB", 6 }, { "CC", 5 },
							{ "DC", 4 }, { "DD", 3 }, { "FD", 2 }, { "FF", 1 }
						};
						
						return harfNotluKayitlar
							.OrderByDescending(k => harfNotuSiralama.ContainsKey(k.HarfNotu ?? "") ? harfNotuSiralama[k.HarfNotu] : 0)
							.ThenByDescending(k => k.KayitTarihi)
							.ThenByDescending(k => k.Id)
							.First();
					}
					else
					{
						// Harf notu yoksa en son kaydı al
						return g
							.OrderByDescending(k => k.KayitTarihi)
							.ThenByDescending(k => k.Id)
							.First();
					}
				})
				.ToList();

			foreach (var kayit in ogrenciSonKayitlari)
			{
				if (!dersMap.ContainsKey(kayit.DersProgramiId))
					continue;

				var ders = dersMap[kayit.DersProgramiId];
				var donemNumarasi = HesaplaDonemNumarasi(ders.Sinif, ders.Donem);

				if (donemNumarasi >= 1 && donemNumarasi <= 8)
				{
					var dersDetay = new
					{
						DersAdi = ders.DersAdi,
						Kredi = kayit.Kredi,
						HarfNotu = kayit.HarfNotu ?? "-",
						HamNot = kayit.HamNot,
						VizeNot = kayit.VizeNot,
						FinalNot = kayit.FinalNot,
						ButNot = kayit.ButNot,
						AkademikYil = kayit.AkademikYil,
						Donem = kayit.Donem,
						Durum = kayit.Durum,
						IsSecmeli = kayit.IsSecmeli,
						IsUstten = kayit.IsUstten,
						IsAlttan = kayit.IsAlttan
					};

					donemDersleri[donemNumarasi].Add(dersDetay);
				}
			}

			// Her dönem için dersleri sırala
			foreach (var donem in donemDersleri.Keys)
			{
				donemDersleri[donem] = donemDersleri[donem]
					.OrderBy(d => ((dynamic)d).DersAdi)
					.ToList();
			}

			// Öğrenci numarasını email'den çıkar
			var ogrenciNo = "Tanımlı Değil";
			if (!string.IsNullOrEmpty(ogrenci.Email))
			{
				var emailParts = ogrenci.Email.Split('@');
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

			ViewBag.Ogrenci = ogrenci;
			ViewBag.OgrenciNo = ogrenciNo;
			ViewBag.DonemDersleri = donemDersleri;
			ViewBag.GenelOrtalama = ogrenci.Ortalama;
			return View();
		}

		// Ders Raporu
		public async Task<IActionResult> DersRaporu()
		{
			var dersler = await _context.DersProgramlari
				.OrderBy(d => d.Sinif)
				.ThenBy(d => d.Donem)
				.ThenBy(d => d.DersAdi)
				.ToListAsync();

			// Her dönem için (1-8) ders raporları oluştur
			var donemDersRaporlari = new Dictionary<int, List<object>>();
			for (int donem = 1; donem <= 8; donem++)
			{
				donemDersRaporlari[donem] = new List<object>();
			}

			// Dönem numarasını hesaplama fonksiyonu
			int HesaplaDonemNumarasi(string sinif, int donem)
			{
				// Sinif formatı: "1. Sınıf", "2. Sınıf", vb.
				var sinifNumarasi = 1;
				if (!string.IsNullOrEmpty(sinif))
				{
					var parts = sinif.Split('.');
					if (parts.Length > 0 && int.TryParse(parts[0].Trim(), out var num))
					{
						sinifNumarasi = num;
					}
				}
				// Dönem numarası: (Sınıf - 1) * 2 + Donem
				// 1. Sınıf Güz (1) = 1, 1. Sınıf Bahar (2) = 2
				// 2. Sınıf Güz (1) = 3, 2. Sınıf Bahar (2) = 4
				// vb.
				return (sinifNumarasi - 1) * 2 + donem;
			}

			// Zorunlu dersleri ve seçmeli ders gruplarını ayır
			var zorunluDersler = dersler.Where(d => !d.IsSecmeli).ToList();
			var secmeliDersler = dersler.Where(d => d.IsSecmeli).ToList();

			// Seçmeli dersleri SecmeliGrupId'ye göre grupla
			var secmeliDersGruplari = secmeliDersler
				.Where(d => d.SecmeliGrupId.HasValue)
				.GroupBy(d => new { 
					Sinif = d.Sinif, 
					Donem = d.Donem, 
					SecmeliGrupId = d.SecmeliGrupId.Value 
				})
				.ToList();

			// Her seçmeli ders grubu için grup adını belirle ve rapor oluştur
			foreach (var grup in secmeliDersGruplari)
			{
				var sinif = grup.Key.Sinif;
				var donem = grup.Key.Donem;
				var grupId = grup.Key.SecmeliGrupId;
				var grupDersleri = grup.ToList();

				// Grup adını belirle
				var sinifNumarasi = ParseSinif(sinif);
				string grupAdi = "";
				
				if (sinifNumarasi == 3)
				{
					if (donem == 1)
					{
						// 3. sınıf Güz: I, II, Üniversite Seçmeli Ders I
						if (grupId == 1) grupAdi = "Seçmeli Ders I";
						else if (grupId == 2) grupAdi = "Seçmeli Ders II";
						else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders I";
					}
					else
					{
						// 3. sınıf Bahar: III, IV, Üniversite Seçmeli Ders II
						if (grupId == 1) grupAdi = "Seçmeli Ders III";
						else if (grupId == 2) grupAdi = "Seçmeli Ders IV";
						else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders II";
					}
				}
				else if (sinifNumarasi == 4)
				{
					if (donem == 1)
					{
						// 4. Sınıf Güz: Seçmeli Ders V, VI, Üniversite Seçmeli Ders III
						if (grupId == 1) grupAdi = "Seçmeli Ders V";
						else if (grupId == 2) grupAdi = "Seçmeli Ders VI";
						else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders III";
					}
					else
					{
						// 4. Sınıf Bahar: Seçmeli Ders VII, Fakülte Teknik Seçmeli Ders, Üniversite Seçmeli Ders IV
						if (grupId == 1) grupAdi = "Seçmeli Ders VII";
						else if (grupId == 2) grupAdi = "Fakülte Teknik Seçmeli Ders";
						else if (grupId == 3) grupAdi = "Üniversite Seçmeli Ders IV";
					}
				}

				if (string.IsNullOrEmpty(grupAdi))
					continue; // Grup adı belirlenemediyse atla

				// ÖNEMLİ: Grup adı olan dersleri filtrele (ör: "Seçmeli Ders VI" adındaki dersler grup adıdır, alt dersler listesinde gösterilmemeli)
				// Sadece gerçek seçmeli dersleri göster (grup adıyla eşleşmeyen dersler)
				var gercekSecmeliDersler = grupDersleri
					.Where(d => !string.Equals(d.DersAdi?.Trim(), grupAdi, StringComparison.OrdinalIgnoreCase))
					.ToList();

				// Bu gruba ait tüm derslerin ID'lerini al (istatistikler için tüm dersleri kullan, ama gösterim için sadece gerçek dersleri kullan)
				var grupDersProgramiIds = grupDersleri.Select(d => d.Id).ToList();

				// Bu gruba ait tüm öğrenci kayıtlarını getir
				var tumKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => grupDersProgramiIds.Contains(k.DersProgramiId))
					.ToListAsync();

				// Her öğrenci için en son/geçerli kaydını bul (aynı grup için)
				var ogrenciSonKayitlari = tumKayitlar
					.GroupBy(k => k.StudentId)
					.Select(g => {
						var harfNotluKayitlar = g.Where(k => !string.IsNullOrEmpty(k.HarfNotu) && 
						                                     k.HarfNotu != "-" && 
						                                     k.HarfNotu != "M" && 
						                                     k.HarfNotu != "G").ToList();
						
						if (harfNotluKayitlar.Any())
						{
							var harfNotuSiralama = new Dictionary<string, int>
							{
								{ "AA", 9 }, { "BA", 8 }, { "BB", 7 }, { "CB", 6 }, { "CC", 5 },
								{ "DC", 4 }, { "DD", 3 }, { "FD", 2 }, { "FF", 1 }
							};
							
							return harfNotluKayitlar
								.OrderByDescending(k => harfNotuSiralama.ContainsKey(k.HarfNotu ?? "") ? harfNotuSiralama[k.HarfNotu] : 0)
								.ThenByDescending(k => k.KayitTarihi)
								.ThenByDescending(k => k.Id)
								.First();
						}
						else
						{
							return g
								.OrderByDescending(k => k.KayitTarihi)
								.ThenByDescending(k => k.Id)
								.First();
						}
					})
					.ToList();

				var toplamOgrenciSayisi = ogrenciSonKayitlari.Count;
				var gecenOgrenciSayisi = ogrenciSonKayitlari
					.Where(k => !string.IsNullOrEmpty(k.HarfNotu) && 
					           k.HarfNotu != "FF" && 
					           k.HarfNotu != "-" && 
					           k.HarfNotu != "M" && 
					           k.HarfNotu != "G")
					.Count();
				var kalanOgrenciSayisi = ogrenciSonKayitlari
					.Where(k => (!string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu == "FF") || 
					           k.Durum == "Kaldi")
					.Count();

				var donemNumarasi = HesaplaDonemNumarasi(sinif, donem);
				if (donemNumarasi >= 1 && donemNumarasi <= 8)
				{
					var dersRaporu = new
					{
						DersProgramiId = grupDersleri.First().Id, // Grup için ilk ders ID'si
						DersAdi = grupAdi, // Grup adı
						ToplamOgrenciSayisi = toplamOgrenciSayisi,
						GecenOgrenciSayisi = gecenOgrenciSayisi,
						KalanOgrenciSayisi = kalanOgrenciSayisi,
						Sinif = sinif,
						Donem = donem,
						IsSecmeliGrup = true, // Seçmeli grup olduğunu belirt
						GrupDersleri = gercekSecmeliDersler.Select(d => new { Id = d.Id, DersAdi = d.DersAdi }).Cast<object>().ToList() // Grup altındaki gerçek dersler (grup adı hariç)
					};

					donemDersRaporlari[donemNumarasi].Add(dersRaporu);
				}
			}

			// Zorunlu dersler için normal rapor oluştur
			var zorunluDerslerGruplanmis = zorunluDersler
				.GroupBy(d => new { 
					DersAdi = d.DersAdi?.Trim() ?? "", 
					Sinif = d.Sinif, 
					Donem = d.Donem 
				})
				.Select(g => g.OrderByDescending(d => d.Id).First())
				.ToList();

			foreach (var ders in zorunluDerslerGruplanmis)
			{
				var donemNumarasi = HesaplaDonemNumarasi(ders.Sinif, ders.Donem);
				
				if (donemNumarasi < 1 || donemNumarasi > 8)
					continue;

				var ayniDersAdiDersProgramiIds = dersler
					.Where(d => (d.DersAdi?.Trim() ?? "") == (ders.DersAdi?.Trim() ?? "") && 
					           d.Sinif == ders.Sinif && 
					           d.Donem == ders.Donem)
					.Select(d => d.Id)
					.ToList();

				var tumKayitlar = await _context.OgrenciDersKayitlari
					.Where(k => ayniDersAdiDersProgramiIds.Contains(k.DersProgramiId))
					.ToListAsync();

				var ogrenciSonKayitlari = tumKayitlar
					.GroupBy(k => k.StudentId)
					.Select(g => {
						var harfNotluKayitlar = g.Where(k => !string.IsNullOrEmpty(k.HarfNotu) && 
						                                     k.HarfNotu != "-" && 
						                                     k.HarfNotu != "M" && 
						                                     k.HarfNotu != "G").ToList();
						
						if (harfNotluKayitlar.Any())
						{
							var harfNotuSiralama = new Dictionary<string, int>
							{
								{ "AA", 9 }, { "BA", 8 }, { "BB", 7 }, { "CB", 6 }, { "CC", 5 },
								{ "DC", 4 }, { "DD", 3 }, { "FD", 2 }, { "FF", 1 }
							};
							
							return harfNotluKayitlar
								.OrderByDescending(k => harfNotuSiralama.ContainsKey(k.HarfNotu ?? "") ? harfNotuSiralama[k.HarfNotu] : 0)
								.ThenByDescending(k => k.KayitTarihi)
								.ThenByDescending(k => k.Id)
								.First();
						}
						else
						{
							return g
								.OrderByDescending(k => k.KayitTarihi)
								.ThenByDescending(k => k.Id)
								.First();
						}
					})
					.ToList();

				var toplamOgrenciSayisi = ogrenciSonKayitlari.Count;
				var gecenOgrenciSayisi = ogrenciSonKayitlari
					.Where(k => !string.IsNullOrEmpty(k.HarfNotu) && 
					           k.HarfNotu != "FF" && 
					           k.HarfNotu != "-" && 
					           k.HarfNotu != "M" && 
					           k.HarfNotu != "G")
					.Count();
				var kalanOgrenciSayisi = ogrenciSonKayitlari
					.Where(k => (!string.IsNullOrEmpty(k.HarfNotu) && k.HarfNotu == "FF") || 
					           k.Durum == "Kaldi")
					.Count();

				var dersRaporu = new
				{
					DersProgramiId = ders.Id,
					DersAdi = ders.DersAdi,
					ToplamOgrenciSayisi = toplamOgrenciSayisi,
					GecenOgrenciSayisi = gecenOgrenciSayisi,
					KalanOgrenciSayisi = kalanOgrenciSayisi,
					Sinif = ders.Sinif,
					Donem = ders.Donem,
					IsSecmeliGrup = false,
					GrupDersleri = (List<object>)null
				};

				donemDersRaporlari[donemNumarasi].Add(dersRaporu);
			}

			ViewBag.DonemDersRaporlari = donemDersRaporlari;
			return View();
		}

		// Ders Detay Sayfası
		public async Task<IActionResult> DersDetay(int dersProgramiId)
		{
			var ders = await _context.DersProgramlari
				.FirstOrDefaultAsync(d => d.Id == dersProgramiId);

			if (ders == null)
			{
				TempData["Error"] = "Ders bulunamadı.";
				return RedirectToAction("DersRaporu");
			}

			// Bu dersi alan öğrenci kayıtlarını getir
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.DersProgramiId == dersProgramiId)
				.ToListAsync();

			// Öğrenci bilgilerini getir
			var ogrenciIds = tumKayitlar.Select(k => k.StudentId).Distinct().ToList();
			var ogrenciler = await _userManager.Users
				.Where(u => ogrenciIds.Contains(u.Id))
				.ToListAsync();
			var ogrenciDict = ogrenciler.ToDictionary(o => o.Id, o => o);

			// Her dönem için (1-8) öğrenci detay listesi oluştur
			var donemOgrenciDetaylari = new Dictionary<int, List<object>>();
			for (int donem = 1; donem <= 8; donem++)
			{
				donemOgrenciDetaylari[donem] = new List<object>();
			}

			// Kayıtları dönemlere göre grupla ve işle
			var kayitlarDonemeGore = tumKayitlar
				.Where(k => k.Donem >= 1 && k.Donem <= 8)
				.GroupBy(k => new { k.StudentId, k.Donem, k.AkademikYil })
				.Select(g => g
					.OrderByDescending(k => k.KayitTarihi)
					.First())
				.ToList();

			foreach (var kayit in kayitlarDonemeGore)
			{
				if (!ogrenciDict.ContainsKey(kayit.StudentId))
					continue;

				var ogrenci = ogrenciDict[kayit.StudentId];

				// Öğrenci numarasını email'den çıkar
				var ogrenciNo = "Tanımlı Değil";
				if (!string.IsNullOrEmpty(ogrenci.Email))
				{
					var emailParts = ogrenci.Email.Split('@');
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

				// Durum belirleme (geçti/kaldı)
				var durum = "Devam";
				var durumRenk = "#999";
				if (!string.IsNullOrEmpty(kayit.HarfNotu))
				{
					if (kayit.HarfNotu == "FF" || kayit.Durum == "Kaldi")
					{
						durum = "Kaldı";
						durumRenk = "#ff3366";
					}
					else if (kayit.HarfNotu != "-" && kayit.HarfNotu != "M" && kayit.HarfNotu != "G")
					{
						durum = "Geçti";
						durumRenk = "#66ff99";
					}
				}
				else if (kayit.Durum == "Gecti")
				{
					durum = "Geçti";
					durumRenk = "#66ff99";
				}
				else if (kayit.Durum == "Kaldi")
				{
					durum = "Kaldı";
					durumRenk = "#ff3366";
				}

				// Sadece geçen ve kalan öğrencileri ekle
				if (durum == "Geçti" || durum == "Kaldı")
				{
					// Not bilgisi
					var notBilgisi = "";
					if (kayit.HamNot.HasValue)
					{
						notBilgisi = kayit.HamNot.Value.ToString();
					}
					else if (kayit.VizeNot.HasValue || kayit.FinalNot.HasValue)
					{
						var notlar = new List<string>();
						if (kayit.VizeNot.HasValue) notlar.Add($"V:{kayit.VizeNot.Value}");
						if (kayit.FinalNot.HasValue) notlar.Add($"F:{kayit.FinalNot.Value}");
						if (kayit.ButNot.HasValue) notlar.Add($"B:{kayit.ButNot.Value}");
						notBilgisi = string.Join(" / ", notlar);
					}
					else if (!string.IsNullOrEmpty(kayit.HarfNotu))
					{
						notBilgisi = kayit.HarfNotu;
					}
					else
					{
						notBilgisi = "-";
					}

					var ogrenciDetay = new
					{
						StudentId = kayit.StudentId,
						OgrenciAdi = $"{ogrenci.Ad ?? ""} {ogrenci.Soyad ?? ""}".Trim(),
						OgrenciNo = ogrenciNo,
						Not = notBilgisi,
						HarfNotu = kayit.HarfNotu ?? "-",
						Durum = durum,
						DurumRenk = durumRenk,
						VizeNot = kayit.VizeNot,
						FinalNot = kayit.FinalNot,
						ButNot = kayit.ButNot,
						HamNot = kayit.HamNot,
						AkademikYil = kayit.AkademikYil,
						Soyad = ogrenci.Soyad ?? "",
						Ad = ogrenci.Ad ?? ""
					};

					// Öğrenciyi ilgili dönemin listesine ekle
					if (donemOgrenciDetaylari.ContainsKey(kayit.Donem))
					{
						donemOgrenciDetaylari[kayit.Donem].Add(ogrenciDetay);
					}
				}
			}

			// Her dönem için öğrencileri sırala (soyad, sonra ad'a göre)
			foreach (var donem in donemOgrenciDetaylari.Keys)
			{
				donemOgrenciDetaylari[donem] = donemOgrenciDetaylari[donem]
					.OrderBy(o => ((dynamic)o).Soyad)
					.ThenBy(o => ((dynamic)o).Ad)
					.ToList();
			}

			ViewBag.Ders = ders;
			ViewBag.DonemOgrenciDetaylari = donemOgrenciDetaylari;
			return View();
		}

		// Öğretmen Raporu
		public async Task<IActionResult> OgretmenRaporu()
		{
			var ogretmenler = await _userManager.GetUsersInRoleAsync("Ogretmen");
			
			var ogretmenRaporlari = new List<object>();
			
			foreach (var ogretmen in ogretmenler.OrderBy(o => o.Soyad).ThenBy(o => o.Ad))
			{
				var dersler = await _context.DersProgramlari
					.Where(d => d.OgretmenId == ogretmen.Id)
					.ToListAsync();

				// Her ders için öğrenci sayısını hesapla
				var dersOgrenciSayilari = new List<object>();
				
				foreach (var ders in dersler)
				{
					var ogrenciSayisi = await _context.OgrenciDersKayitlari
						.Where(k => k.DersProgramiId == ders.Id)
						.Select(k => k.StudentId)
						.Distinct()
						.CountAsync();

					dersOgrenciSayilari.Add(new
					{
						DersAdi = ders.DersAdi,
						OgrenciSayisi = ogrenciSayisi
					});
				}

				ogretmenRaporlari.Add(new
				{
					AdSoyad = $"{ogretmen.Ad ?? ""} {ogretmen.Soyad ?? ""}".Trim(),
					DersSayisi = dersler.Count,
					Dersler = dersOgrenciSayilari
				});
			}

			ViewBag.OgretmenRaporlari = ogretmenRaporlari;
			return View();
		}

		// Öğrenci Detay Sayfası
		public async Task<IActionResult> OgrenciDetay(string studentId)
		{
			if (string.IsNullOrEmpty(studentId))
			{
				TempData["Error"] = "Öğrenci ID'si belirtilmedi.";
				return RedirectToAction("Kullanicilar");
			}

			var ogrenci = await _userManager.FindByIdAsync(studentId);
			if (ogrenci == null)
			{
				TempData["Error"] = "Öğrenci bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			// Aktif dönem bilgisini al
			var (aktifYil, aktifDonem) = await _sistemTarihiService.GetAktifDonemAsync();

			// Aktif dönemdeki derslerini getir
			var aktifDonemDersleri = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && 
				           k.AkademikYil == aktifYil && 
				           k.Donem == aktifDonem)
				.Include(k => k.DersProgrami)
				.ToListAsync();

			// Öğretmen bilgilerini al
			var dersProgramiIds = aktifDonemDersleri.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var ogretmenIds = dersProgramlari.Select(d => d.OgretmenId).Distinct().ToList();
			var ogretmenler = await _userManager.Users
				.Where(u => ogretmenIds.Contains(u.Id))
				.ToListAsync();
			var ogretmenDict = ogretmenler.ToDictionary(o => o.Id, o => $"{o.Ad} {o.Soyad}");

			// Tüm notlarını getir (tüm dönemler)
			var tumNotlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && 
				           (k.VizeNot.HasValue || k.FinalNot.HasValue || k.ButNot.HasValue || !string.IsNullOrEmpty(k.HarfNotu)))
				.Include(k => k.DersProgrami)
				.ToListAsync();

			// Ders programı bilgilerini al (notlar için sıralama)
			var tumNotlarDersProgramiIds = tumNotlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var tumNotlarDersProgramlari = await _context.DersProgramlari
				.Where(d => tumNotlarDersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var tumNotlarDersMap = tumNotlarDersProgramlari.ToDictionary(d => d.Id, d => d);

			// Sıralama yap
			tumNotlar = tumNotlar
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ThenBy(k => tumNotlarDersMap.ContainsKey(k.DersProgramiId) ? tumNotlarDersMap[k.DersProgramiId].DersAdi : "")
				.ToList();

			// Transkript bilgilerini hesapla - Veritabanındaki hazır verileri kullan
			var genelAGNO = (double)(ogrenci.Ortalama ?? 0);
			var donemAGNOLari = await _context.OgrenciDonemAGNOLari
				.Where(a => a.StudentId == studentId)
				.OrderByDescending(a => a.AkademikYil)
				.ThenByDescending(a => a.Donem)
				.ToDictionaryAsync(a => (a.AkademikYil, a.Donem), a => (double)a.AGNO);

			// Transkript kayıtları (tüm dönemler, harf notu olanlar)
			var transkriptKayitlari = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && 
				           !string.IsNullOrEmpty(k.HarfNotu) && 
				           k.HarfNotu != "-" && 
				           k.HarfNotu != "M" && 
				           k.HarfNotu != "G")
				.Include(k => k.DersProgrami)
				.ToListAsync();

			// Transkript için sıralama
			var transkriptDersProgramiIds = transkriptKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
			var transkriptDersProgramlari = await _context.DersProgramlari
				.Where(d => transkriptDersProgramiIds.Contains(d.Id))
				.ToListAsync();
			var transkriptDersMap = transkriptDersProgramlari.ToDictionary(d => d.Id, d => d);

			transkriptKayitlari = transkriptKayitlari
				.OrderByDescending(k => k.AkademikYil)
				.ThenByDescending(k => k.Donem)
				.ThenBy(k => transkriptDersMap.ContainsKey(k.DersProgramiId) ? transkriptDersMap[k.DersProgramiId].DersAdi : "")
				.ToList();

			ViewBag.Ogrenci = ogrenci;
			ViewBag.AktifDonemDersleri = aktifDonemDersleri;
			ViewBag.DersProgramlari = dersProgramlari;
			ViewBag.OgretmenDict = ogretmenDict;
			ViewBag.TumNotlar = tumNotlar;
			ViewBag.TumDersMap = tumNotlarDersMap;
			ViewBag.GenelAGNO = genelAGNO;
			ViewBag.DonemAGNOLari = donemAGNOLari;
			ViewBag.TranskriptKayitlari = transkriptKayitlari;
			ViewBag.TranskriptDersMap = transkriptDersMap;
			ViewBag.AktifYil = aktifYil;
			ViewBag.AktifDonem = aktifDonem;

			return View();
		}

		// Öğrenci Not Güncelleme (Admin tarafından)
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgrenciNotGuncelle(int kayitId, int? vizeNot, int? finalNot, int? butNot)
		{
			var kayit = await _context.OgrenciDersKayitlari
				.Include(k => k.DersProgrami)
				.FirstOrDefaultAsync(k => k.Id == kayitId);

			if (kayit == null)
			{
				TempData["Error"] = "Ders kaydı bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			var ogrenci = await _userManager.FindByIdAsync(kayit.StudentId);
			if (ogrenci == null)
			{
				TempData["Error"] = "Öğrenci bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			var admin = await _userManager.GetUserAsync(User);
			var adminAdi = admin != null ? $"{admin.Ad} {admin.Soyad}" : "Admin";

			// Eski değerleri kaydet (log için)
			var eskiVizeNot = kayit.VizeNot;
			var eskiFinalNot = kayit.FinalNot;
			var eskiButNot = kayit.ButNot;
			var dersAdi = kayit.DersProgrami?.DersAdi ?? "Bilinmeyen Ders";
			var ogrenciAdi = $"{ogrenci.Ad} {ogrenci.Soyad}";

			// Notları güncelle
			if (vizeNot.HasValue)
			{
				kayit.VizeNot = vizeNot.Value >= 0 && vizeNot.Value <= 100 ? vizeNot.Value : null;
			}
			if (finalNot.HasValue)
			{
				kayit.FinalNot = finalNot.Value >= 0 && finalNot.Value <= 100 ? finalNot.Value : null;
			}
			if (butNot.HasValue)
			{
				kayit.ButNot = butNot.Value >= 0 && butNot.Value <= 100 ? butNot.Value : null;
			}

			// Ham notu yeniden hesapla
			var finalNotuKullanilacak = kayit.ButNot.HasValue ? kayit.ButNot.Value : kayit.FinalNot;
			if (kayit.VizeNot.HasValue && finalNotuKullanilacak.HasValue)
			{
				kayit.HamNot = (int)Math.Round(kayit.VizeNot.Value * 0.4 + finalNotuKullanilacak.Value * 0.6);
			}
			else if (finalNotuKullanilacak.HasValue)
			{
				kayit.HamNot = finalNotuKullanilacak.Value;
			}
			else if (kayit.VizeNot.HasValue)
			{
				kayit.HamNot = kayit.VizeNot.Value;
			}

			await _context.SaveChangesAsync();

			// Log kaydı oluştur
			var logMesaji = "";
			if (eskiVizeNot != kayit.VizeNot)
			{
				logMesaji += $"Vize notu: {eskiVizeNot ?? 0} → {kayit.VizeNot ?? 0}. ";
			}
			if (eskiFinalNot != kayit.FinalNot)
			{
				logMesaji += $"Final notu: {eskiFinalNot ?? 0} → {kayit.FinalNot ?? 0}. ";
			}
			if (eskiButNot != kayit.ButNot)
			{
				logMesaji += $"Büt notu: {eskiButNot ?? 0} → {kayit.ButNot ?? 0}. ";
			}

			if (!string.IsNullOrEmpty(logMesaji))
			{
				// Log kaydını veritabanına ekle (mevcut audit tablosunu kullan)
				try
				{
					await _context.Database.ExecuteSqlRawAsync(
						"INSERT INTO OgrenciDersKayitlariAudit (KayitId, StudentId, DersProgramiId, IslemTipi, EskiVizeNot, YeniVizeNot, EskiFinalNot, YeniFinalNot, IslemTarihi, KullaniciAdi) " +
						"VALUES ({0}, {1}, {2}, {3}, {4}, {5}, {6}, {7}, GETDATE(), {8})",
						kayit.Id, kayit.StudentId, kayit.DersProgramiId, "UPDATE", eskiVizeNot, kayit.VizeNot, eskiFinalNot, kayit.FinalNot, $"{adminAdi} - {logMesaji.Trim()}");
				}
				catch (Exception)
				{
					// Log tablosu yoksa veya hata olursa sessizce devam et
				}
			}

			TempData["Success"] = $"{ogrenciAdi} öğrencisinin {dersAdi} dersinin notları başarıyla güncellendi.";
			return RedirectToAction("OgrenciDetay", new { studentId = kayit.StudentId });
		}

	
		[HttpPost]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> OgretmenSil(string userId)
		{
			if (string.IsNullOrEmpty(userId))
			{
				TempData["Error"] = "Öğretmen bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			var user = await _userManager.FindByIdAsync(userId);
			if (user == null)
			{
				TempData["Error"] = "Öğretmen bulunamadı.";
				return RedirectToAction("Kullanicilar");
			}

			// Admin silinemez
			if (await _userManager.IsInRoleAsync(user, "Admin"))
			{
				TempData["Error"] = "Admin kullanıcısı silinemez.";
				return RedirectToAction("Kullanicilar");
			}

			try
			{
				// 1. Öğretmenin verdiği dersleri bul
				var ogretmenDersleri = await _context.DersProgramlari
					.Where(d => d.OgretmenId == user.Id)
					.ToListAsync();

				if (ogretmenDersleri.Any())
				{
					var dersIds = ogretmenDersleri.Select(d => d.Id).ToList();

					// 2. Bu derslere yapılan öğrenci kayıtlarını sil
					var ogrenciKayitlari = await _context.OgrenciDersKayitlari
						.Where(k => dersIds.Contains(k.DersProgramiId))
						.ToListAsync();

					if (ogrenciKayitlari.Any())
					{
						_context.OgrenciDersKayitlari.RemoveRange(ogrenciKayitlari);
					}

					// 3. Bu derslerin sınav tarihlerini sil
					var sinavTarihleri = await _context.SinavTarihleri
						.Where(s => dersIds.Contains(s.DersProgramiId))
						.ToListAsync();

					if (sinavTarihleri.Any())
					{
						_context.SinavTarihleri.RemoveRange(sinavTarihleri);
					}

					// 4. Dersleri sil
					_context.DersProgramlari.RemoveRange(ogretmenDersleri);
					await _context.SaveChangesAsync();
				}

				// 5. Öğretmen kullanıcısını sil
				var result = await _userManager.DeleteAsync(user);

				if (result.Succeeded)
				{
					TempData["Success"] = $"Öğretmen {user.Email} ve ilgili tüm veriler (dersler, kayıtlar) başarıyla silindi.";
				}
				else
				{
					TempData["Error"] = $"Öğretmen silinirken hata oluştu: {string.Join(", ", result.Errors.Select(e => e.Description))}";
				}
			}
			catch (Exception ex)
			{
				TempData["Error"] = $"İşlem sırasında bir hata oluştu: {ex.Message}";
			}

			return RedirectToAction("Kullanicilar");
		}

		// MEZUNLAR SAYFASI
		public async Task<IActionResult> Mezunlar()
		{
			// Mezun olan öğrencileri getir
			var ogrenciler = await _userManager.GetUsersInRoleAsync("Ogrenci");
			var mezunlar = ogrenciler
				.Where(o => o.Mezun)
				.OrderByDescending(o => o.MezuniyetTarihi) // En son mezun olan en üstte
				.ThenBy(o => o.Email)
				.ToList();

			// AGNO bilgilerini getir
			var ogrenciIds = mezunlar.Select(o => o.Id).ToList();
			var tumDonemAGNOLari = await _context.OgrenciDonemAGNOLari
				.Where(a => ogrenciIds.Contains(a.StudentId))
				.ToListAsync();

			var ogrenciAGNOLari = new Dictionary<string, (double GenelAGNO, Dictionary<(int Yil, int Donem), double> DonemAGNOLari)>();
			foreach (var ogrenci in mezunlar)
			{
				var genelAGNO = (double)(ogrenci.Ortalama ?? 0);
				var donemAGNOListesi = tumDonemAGNOLari
					.Where(a => a.StudentId == ogrenci.Id)
					.ToDictionary(a => (a.AkademikYil, a.Donem), a => (double)a.AGNO);
				
				ogrenciAGNOLari[ogrenci.Id] = (genelAGNO, donemAGNOListesi);
			}

			ViewBag.OgrenciAGNOLari = ogrenciAGNOLari;

			return View(mezunlar);
		}

		// TRANSKRİPT GÖRÜNTÜLEME (Admin için)
		public async Task<IActionResult> Transkript(string id)
		{
			if (string.IsNullOrEmpty(id))
			{
				TempData["Error"] = "Öğrenci bulunamadı.";
				return RedirectToAction("Mezunlar");
			}

			var user = await _userManager.FindByIdAsync(id);
			if (user == null)
			{
				TempData["Error"] = "Öğrenci bulunamadı.";
				return RedirectToAction("Mezunlar");
			}

			// Öğrenci bilgilerini hazırla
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
							ogrenciNo = "1";
						}
						else
						{
							ogrenciNo = numara;
						}
					}
					else
					{
						ogrenciNo = username;
					}
				}
			}

			var ad = user.Ad ?? "";
			var soyad = user.Soyad ?? "";

			// Transkript verilerini hazırla (OgrenciController'dan alıntı/uyarlama)
			// ÖNEMLİ: Sadece harf notu olan kayıtları al (transkript için)
			var tumKayitlar = await _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == user.Id && 
				           !string.IsNullOrEmpty(k.HarfNotu) && 
				           k.HarfNotu != "-" && 
				           k.HarfNotu != "M" && 
				           k.HarfNotu != "G")
				.ToListAsync();

			// Ders programı bilgilerini getir
			var dersProgramiIds = tumKayitlar.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = await _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToListAsync();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// ÖNEMLİ: Aynı ders adı + akademik yıl + dönem kombinasyonu için sadece en son/geçerli kaydı al
			// Öncelik: 1) Harf notu olan kayıtlar, 2) En son kayıt tarihi, 3) En yüksek ID
			var filtreliKayitlar = tumKayitlar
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

			// Dönem gruplarını oluştur (filtrelenmiş kayıtlardan)
			var donemGruplari = filtreliKayitlar
				.GroupBy(k => new { k.AkademikYil, k.Donem })
				.Select(g => new
				{
					Key = g.Key,
					Yil = g.Key.AkademikYil,
					Donem = g.Key.Donem,
					Dersler = g.OrderBy(k => dersMap.ContainsKey(k.DersProgramiId) ? dersMap[k.DersProgramiId].DersAdi : "").ToList()
				})
				.OrderBy(g => g.Yil)
				.ThenBy(g => g.Donem)
				.ToList();
				
			// Dönem gruplarını ViewBag'e uygun formata çevir
			var donemGruplariViewBag = new Dictionary<dynamic, List<OgrenciDersKaydi>>();
			foreach (var grup in donemGruplari)
			{
				donemGruplariViewBag[grup.Key] = grup.Dersler;
			}

			// AGNO Hesaplamaları
			var genelAGNO = (double)(user.Ortalama ?? 0);
			var donemAGNOLari = await _context.OgrenciDonemAGNOLari
				.Where(a => a.StudentId == user.Id)
				.ToDictionaryAsync(a => (a.AkademikYil, a.Donem), a => (double)a.AGNO);

			var ilkKayit = tumKayitlar.OrderBy(k => k.KayitTarihi).FirstOrDefault();
			var baslangicYili = ilkKayit?.AkademikYil ?? DateTime.Now.Year;

			ViewBag.OgrenciNo = ogrenciNo;
			ViewBag.Ad = ad;
			ViewBag.Soyad = soyad;
			ViewBag.Bolum = user.Bolum ?? "Bilgisayar Mühendisliği";
			ViewBag.Sinif = user.Sinif ?? "Tanımlı Değil";
			ViewBag.BaslangicYili = baslangicYili;
			ViewBag.AktifAGNO = genelAGNO;
			ViewBag.Email = user.Email;
			ViewBag.Mezun = user.Mezun;
			ViewBag.MezuniyetTarihi = user.MezuniyetTarihi;
			
			// Eksik ViewBag'ler
			ViewBag.TumKayitlar = tumKayitlar;
			ViewBag.DersMap = dersMap; // Bu helper'ı CheckAndSetMezuniyetAsync için oluşturmuştum, burada da kullanıyorum
			ViewBag.DonemGruplari = donemGruplariViewBag;
			ViewBag.GenelAGNO = genelAGNO;
			ViewBag.DonemAGNOLari = donemAGNOLari;
			ViewBag.User = user;

			return View(user); 
		}
	}
}

