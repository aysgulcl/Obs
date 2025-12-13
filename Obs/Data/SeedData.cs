using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Obs.Models;

namespace Obs.Data
{
	public static class SeedData
	{
		public static async Task EnsureSeedData(IServiceProvider serviceProvider)
		{
			using var scope = serviceProvider.CreateScope();
			var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
			var logger = loggerFactory.CreateLogger("SeedData");
			var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
			var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
			var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

			try
			{
				const string adminRoleName = "Admin";
				const string teacherRoleName = "Ogretmen";
				const string studentRoleName = "Ogrenci";

			const string adminEmail = "admin@obs.local";
			const string teacherEmail = "ogretmen@obs.local";
			const string teacher2Email = "ogretmen2@obs.local";
			const string teacher3Email = "ogretmen3@obs.local";
			const string teacher4Email = "ogretmen4@obs.local";

			const string adminPassword = "Admin!12345";
			const string teacherPassword = "Ogretmen!12345";

				// Roller yoksa oluştur
			if (!await roleManager.RoleExistsAsync(adminRoleName))
			{
				await roleManager.CreateAsync(new IdentityRole(adminRoleName));
			}
			if (!await roleManager.RoleExistsAsync(teacherRoleName))
			{
				await roleManager.CreateAsync(new IdentityRole(teacherRoleName));
			}
			if (!await roleManager.RoleExistsAsync(studentRoleName))
			{
				await roleManager.CreateAsync(new IdentityRole(studentRoleName));
			}

			// Admin kullanıcı yoksa oluştur
			var adminUser = await userManager.FindByEmailAsync(adminEmail);
			if (adminUser == null)
			{
				adminUser = new ApplicationUser
				{
					UserName = adminEmail,
					Email = adminEmail,
					EmailConfirmed = true,
					IsApproved = true
				};
				var createResult = await userManager.CreateAsync(adminUser, adminPassword);
				if (!createResult.Succeeded)
				{
					throw new Exception("Admin kullanici olusturulamadi: " + string.Join(", ", createResult.Errors.Select(e => e.Description)));
				}
			}
			else
			{
				// Parolayı her çalıştırmada bilinen değere sabitle
				var hasPassword = await userManager.HasPasswordAsync(adminUser);
				if (hasPassword)
				{
					var removeResult = await userManager.RemovePasswordAsync(adminUser);
					if (!removeResult.Succeeded)
					{
						throw new Exception("Admin parolasi kaldirilamadi: " + string.Join(", ", removeResult.Errors.Select(e => e.Description)));
					}
				}
				var addPwd = await userManager.AddPasswordAsync(adminUser, adminPassword);
				if (!addPwd.Succeeded)
				{
					throw new Exception("Admin parolasi atanamadi: " + string.Join(", ", addPwd.Errors.Select(e => e.Description)));
				}
			}

			// Admin kilit durumunu sıfırla
			adminUser.LockoutEnd = null;
			adminUser.AccessFailedCount = 0;
			await userManager.UpdateAsync(adminUser);

			// Admin rolünde değilse ekle
			if (!await userManager.IsInRoleAsync(adminUser, adminRoleName))
			{
				await userManager.AddToRoleAsync(adminUser, adminRoleName);
			}

			// Öğretmen kullanıcı
			var teacherUser = await userManager.FindByEmailAsync(teacherEmail);
			if (teacherUser == null)
			{
				teacherUser = new ApplicationUser
				{
					UserName = teacherEmail,
					Email = teacherEmail,
					EmailConfirmed = true,
					IsApproved = true
				};
				var teacherCreate = await userManager.CreateAsync(teacherUser, teacherPassword);
				if (!teacherCreate.Succeeded)
				{
					throw new Exception("Ogretmen kullanici olusturulamadi: " + string.Join(", ", teacherCreate.Errors.Select(e => e.Description)));
				}
			}
			else
			{
				var hasPassword = await userManager.HasPasswordAsync(teacherUser);
				if (hasPassword)
				{
					var removeResult = await userManager.RemovePasswordAsync(teacherUser);
					if (!removeResult.Succeeded)
					{
						throw new Exception("Ogretmen parolasi kaldirilamadi: " + string.Join(", ", removeResult.Errors.Select(e => e.Description)));
					}
				}
				var addPwd = await userManager.AddPasswordAsync(teacherUser, teacherPassword);
				if (!addPwd.Succeeded)
				{
					throw new Exception("Ogretmen parolasi atanamadi: " + string.Join(", ", addPwd.Errors.Select(e => e.Description)));
				}
			}
			teacherUser.LockoutEnd = null;
			teacherUser.AccessFailedCount = 0;
			await userManager.UpdateAsync(teacherUser);
			if (!await userManager.IsInRoleAsync(teacherUser, teacherRoleName))
			{
				await userManager.AddToRoleAsync(teacherUser, teacherRoleName);
			}

			// Öğretmen 2 (2. Sınıf)
			var teacher2User = await userManager.FindByEmailAsync(teacher2Email);
			if (teacher2User == null)
			{
				teacher2User = new ApplicationUser
				{
					UserName = teacher2Email,
					Email = teacher2Email,
					EmailConfirmed = true,
					IsApproved = true
				};
				var teacher2Create = await userManager.CreateAsync(teacher2User, teacherPassword);
				if (!teacher2Create.Succeeded)
				{
					throw new Exception("Ogretmen2 kullanici olusturulamadi: " + string.Join(", ", teacher2Create.Errors.Select(e => e.Description)));
				}
			}
			else
			{
				var hasPassword = await userManager.HasPasswordAsync(teacher2User);
				if (hasPassword)
				{
					var removeResult = await userManager.RemovePasswordAsync(teacher2User);
					if (!removeResult.Succeeded)
					{
						throw new Exception("Ogretmen2 parolasi kaldirilamadi: " + string.Join(", ", removeResult.Errors.Select(e => e.Description)));
					}
				}
				var addPwd = await userManager.AddPasswordAsync(teacher2User, teacherPassword);
				if (!addPwd.Succeeded)
				{
					throw new Exception("Ogretmen2 parolasi atanamadi: " + string.Join(", ", addPwd.Errors.Select(e => e.Description)));
				}
			}
			teacher2User.LockoutEnd = null;
			teacher2User.AccessFailedCount = 0;
			await userManager.UpdateAsync(teacher2User);
			if (!await userManager.IsInRoleAsync(teacher2User, teacherRoleName))
			{
				await userManager.AddToRoleAsync(teacher2User, teacherRoleName);
			}

			// Öğretmen 3 (3. Sınıf)
			var teacher3User = await userManager.FindByEmailAsync(teacher3Email);
			if (teacher3User == null)
			{
				teacher3User = new ApplicationUser
				{
					UserName = teacher3Email,
					Email = teacher3Email,
					EmailConfirmed = true,
					IsApproved = true
				};
				var teacher3Create = await userManager.CreateAsync(teacher3User, teacherPassword);
				if (!teacher3Create.Succeeded)
				{
					throw new Exception("Ogretmen3 kullanici olusturulamadi: " + string.Join(", ", teacher3Create.Errors.Select(e => e.Description)));
				}
			}
			else
			{
				var hasPassword = await userManager.HasPasswordAsync(teacher3User);
				if (hasPassword)
				{
					var removeResult = await userManager.RemovePasswordAsync(teacher3User);
					if (!removeResult.Succeeded)
					{
						throw new Exception("Ogretmen3 parolasi kaldirilamadi: " + string.Join(", ", removeResult.Errors.Select(e => e.Description)));
					}
				}
				var addPwd = await userManager.AddPasswordAsync(teacher3User, teacherPassword);
				if (!addPwd.Succeeded)
				{
					throw new Exception("Ogretmen3 parolasi atanamadi: " + string.Join(", ", addPwd.Errors.Select(e => e.Description)));
				}
			}
			teacher3User.LockoutEnd = null;
			teacher3User.AccessFailedCount = 0;
			await userManager.UpdateAsync(teacher3User);
			if (!await userManager.IsInRoleAsync(teacher3User, teacherRoleName))
			{
				await userManager.AddToRoleAsync(teacher3User, teacherRoleName);
			}

			// Öğretmen 4 (4. Sınıf)
			var teacher4User = await userManager.FindByEmailAsync(teacher4Email);
			if (teacher4User == null)
			{
				teacher4User = new ApplicationUser
				{
					UserName = teacher4Email,
					Email = teacher4Email,
					EmailConfirmed = true,
					IsApproved = true
				};
				var teacher4Create = await userManager.CreateAsync(teacher4User, teacherPassword);
				if (!teacher4Create.Succeeded)
				{
					throw new Exception("Ogretmen4 kullanici olusturulamadi: " + string.Join(", ", teacher4Create.Errors.Select(e => e.Description)));
				}
			}
			else
			{
				var hasPassword = await userManager.HasPasswordAsync(teacher4User);
				if (hasPassword)
				{
					var removeResult = await userManager.RemovePasswordAsync(teacher4User);
					if (!removeResult.Succeeded)
					{
						throw new Exception("Ogretmen4 parolasi kaldirilamadi: " + string.Join(", ", removeResult.Errors.Select(e => e.Description)));
					}
				}
				var addPwd = await userManager.AddPasswordAsync(teacher4User, teacherPassword);
				if (!addPwd.Succeeded)
				{
					throw new Exception("Ogretmen4 parolasi atanamadi: " + string.Join(", ", addPwd.Errors.Select(e => e.Description)));
				}
			}
			teacher4User.LockoutEnd = null;
			teacher4User.AccessFailedCount = 0;
			await userManager.UpdateAsync(teacher4User);
			if (!await userManager.IsInRoleAsync(teacher4User, teacherRoleName))
			{
				await userManager.AddToRoleAsync(teacher4User, teacherRoleName);
			}

			// Test ders programı ve öğrenci kayıtları
			// ÖNEMLİ: Seed data metodunu devre dışı bıraktık
			// "Tüm Öğretmen Derslerini Sıfırla" butonu kalıcı olarak çalışması için
			// Dersler artık sadece admin panelinden manuel olarak eklenebilir
			await SeedSampleCoursesAsync(context, userManager, logger);
			// logger.LogInformation("Seed ders programı devre dışı bırakıldı. Dersler admin panelinden manuel olarak eklenebilir.");

			await SeedSampleCoursesAsync(context, userManager, logger);
			
			// 40 Öğrenci oluştur ve 1. Sınıf derslerine kaydet
			await SeedStudentsAndRegistrationsAsync(context, userManager, logger);

			logger.LogInformation("Seed veri başarıyla yüklendi.");
			}
			catch (Exception ex)
			{
				logger.LogError(ex, "Seed veri yüklenirken hata oluştu.");
				throw;
			}
		}

		private static async Task SeedStudentsAndRegistrationsAsync(ApplicationDbContext context, UserManager<ApplicationUser> userManager, ILogger logger)
		{
			// 1. Sınıf Güz derslerini bul
			var birSinifGuzDersleri = await context.DersProgramlari
				.Where(d => d.Sinif == "1. Sınıf" && d.Donem == 1)
				.ToListAsync();

			if (!birSinifGuzDersleri.Any())
			{
				logger.LogWarning("1. Sınıf Güz dersleri bulunamadı, öğrenci kaydı yapılamadı.");
				return;
			}

			logger.LogInformation($"1. Sınıf Güz dönemi için {birSinifGuzDersleri.Count} ders bulundu. Toplam Kredi: {birSinifGuzDersleri.Sum(d => d.Kredi)}");

			for (int i = 1; i <= 40; i++)
			{
				var email = $"ogrenci{i}@obs.local";
				var user = await userManager.FindByEmailAsync(email);

				if (user == null)
				{
					user = new ApplicationUser
					{
						UserName = email,
						Email = email,
						EmailConfirmed = true,
						Ad = $"Öğrenci",
						Soyad = $"{i}",
						// OgrenciNo = $"2024{i:000}", // ApplicationUser'da yok
						Bolum = "Bilgisayar Mühendisliği",
						Sinif = "1. Sınıf",
						IsApproved = true
					};

					var result = await userManager.CreateAsync(user, "Ogrenci!12345");
					if (result.Succeeded)
					{
						await userManager.AddToRoleAsync(user, "Ogrenci");
						logger.LogInformation($"{email} oluşturuldu.");
					}
					else
					{
						logger.LogError($"{email} oluşturulamadı: {string.Join(", ", result.Errors.Select(e => e.Description))}");
						continue;
					}
				}

				// Ders kayıtlarını yap
				foreach (var ders in birSinifGuzDersleri)
				{
					// Öğrenci zaten kayıtlı mı kontrol et (DersProgramiId ve StudentId ile)
					var kayitVarMi = await context.OgrenciDersKayitlari
						.AnyAsync(k => k.StudentId == user.Id && k.DersProgramiId == ders.Id);

					if (!kayitVarMi)
					{
						context.OgrenciDersKayitlari.Add(new OgrenciDersKaydi
						{
							StudentId = user.Id,
							DersProgramiId = ders.Id,
							AkademikYil = 2024,
							Donem = 1, // 1: Güz
							KayitTarihi = DateTime.Now,
							Kredi = ders.Kredi,
							IsSecmeli = ders.IsSecmeli,
							Durum = "Devam"
						});
					}
				}
			}

			await context.SaveChangesAsync();
			logger.LogInformation("40 öğrenci oluşturuldu ve 1. sınıf derslerine kaydedildi.");
		}

		private static async Task SeedSampleCoursesAsync(ApplicationDbContext context, UserManager<ApplicationUser> userManager, ILogger logger)
		{
			// Her sınıf için ayrı öğretmen
			var teacher1 = await userManager.FindByEmailAsync("ogretmen@obs.local");   // 1. Sınıf
			var teacher2 = await userManager.FindByEmailAsync("ogretmen2@obs.local");  // 2. Sınıf
			var teacher3 = await userManager.FindByEmailAsync("ogretmen3@obs.local");  // 3. Sınıf
			var teacher4 = await userManager.FindByEmailAsync("ogretmen4@obs.local");  // 4. Sınıf

			if (teacher1 == null || teacher2 == null || teacher3 == null || teacher4 == null)
			{
				logger.LogWarning("Öğretmen kullanıcıları bulunamadı, test dersleri oluşturulamadı.");
				return;
			}

			// Müfredat panelindeki gerçek dersler (görsellerdeki müfredata göre)
			var mufredat = new Dictionary<string, List<(string DersAdi, int Kredi)>>
			{
				["1. Sınıf"] = new List<(string, int)>
				{
					// 1. Yarıyıl (Güz) - Toplam: 30 kredi
					("Yabancı Dil I", 2),
					("Matematik I", 6),
					("Fizik I", 6),
					("Kimya", 6),
					("Bilgisayar Mühendisliğine Giriş", 2),
					("Programlamaya Giriş", 6),
					("Bilişim Teknolojilerine Giriş", 2),
					// 2. Yarıyıl (Bahar) - Toplam: 30 kredi
					("Yabancı Dil II", 2),
					("Matematik II", 6),
					("Fizik II", 6),
					("Lineer Cebir", 5),
					("Ayrık Matematik", 5),
					("Nesneye Yönelik Programlama", 6)
				},
				["2. Sınıf"] = new List<(string, int)>
				{
					// 3. Yarıyıl (Güz) - Toplam: 30 kredi
					("Türk Dili I", 2),
					("Atatürk İlkeleri ve İnkılap Tarihi I", 2),
					("Diferansiyel Denklemler", 5),
					("Sayısal Tasarım", 6),
					("Veri Yapıları ve Algoritmalar", 5),
					("Görsel Programlama", 5),
					("Programlama Dilleri", 5),
					// 4. Yarıyıl (Bahar) - Toplam: 30 kredi
					("Türk Dili II", 2),
					("Atatürk İlkeleri ve İnkılap Tarihi II", 2),
					("Olasılık ve İstatistik", 4),
					("Bilgisayar Organizasyonu ve Tasarım", 5),
					("Otomata Teorisi", 4),
					("Web Programlama", 4),
					("Elektronik Devreler", 5),
					("Sinyaller ve Sistemler", 4)
				},
				["3. Sınıf"] = new List<(string, int)>
				{
					// 5. Yarıyıl (Güz) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					("İşletim Sistemleri", 5),
					("Yazılım Mühendisliği", 5),
					("Mikrodenetleyiciler", 6),
					("Veri Tabanı Yönetim Sistemleri", 5),
					
					// 5. Yarıyıl (Güz) - Seçmeli
					("Seçmeli Ders I", 3),
					("Seçmeli Ders II", 3),
					("Üniversite Seçmeli Ders I ", 3),
					// 6. Yarıyıl (Bahar) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					("Veritabanı Yönetim Sistemleri", 5),
					("Bilgisayar Ağları", 5),
					("Yazılım Mühendisliği", 6),
					("Mikroişlemciler ve Mikrodenetleyiciler", 5),
					// 6. Yarıyıl (Bahar) - Seçmeli
					("Seçmeli Ders III", 3),
					("Seçmeli Ders IV", 3),
					("Üniversite Seçmeli Ders II", 3)
				},
				["4. Sınıf"] = new List<(string, int)>
				{
					// 7. Yarıyıl (Güz) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					("İş Sağlığı ve Güvenliği", 3),
					("Bitirme Projesi I", 4),
					("Bilgi Güvenliği", 5),
					("Dağıtık Sistemler", 5),
					("Staj I", 4),
					// 7. Yarıyıl (Güz) - Seçmeli
					("Seçmeli Ders V", 3),
					("Seçmeli Ders VI", 3),
					("Üniversite Seçmeli Ders III", 3),
					// 8. Yarıyıl (Bahar) - Zorunlu + Seçmeli = 30 kredi (Zorunlu: 21, Seçmeli: 9)
					("Bitirme Projesi II", 6),
					("Staj II", 6),
					("Bilgisayar Müh. Lab", 5),
					("Yazılım Proje Yönetimi", 4),
					("Seçmeli Ders VII", 3),
					("Fakülte Teknik Seçmeli Ders", 3),
					("Üniversite Seçmeli Ders IV", 3)
				}
			};

			var siniflar = new[] { "1. Sınıf", "2. Sınıf", "3. Sınıf", "4. Sınıf" };
			var ogretmenler = new[] { teacher1, teacher2, teacher3, teacher4 };
			var gunler = new[] { "Pazartesi", "Salı", "Çarşamba", "Perşembe", "Cuma" };
			var saatler = new[] { "09:00", "11:00", "13:00", "15:00", "16:00" };

			// Her sınıf için öğretmen atamalarını kontrol et ve eksik dersleri ekle
			for (int sinifIndex = 0; sinifIndex < siniflar.Length; sinifIndex++)
			{
				var sinif = siniflar[sinifIndex];
				var ogretmen = ogretmenler[sinifIndex];
				var sinifNumarasi = sinifIndex + 1; // 1, 2, 3, 4

				if (!mufredat.ContainsKey(sinif))
				{
					logger.LogWarning($"{sinif} için müfredat bulunamadı.");
					continue;
				}

				var dersler = mufredat[sinif];
				var yeniDersler = new List<DersProgrami>();

				// ÖNEMLİ: Her ders sadece kendi döneminde oluşturulmalı
				// "I" ile biten dersler Güz (Donem=1), "II" ile biten dersler Bahar (Donem=2)
				// Diğer dersler için ders adına göre dönem belirle
				for (int i = 0; i < dersler.Count; i++)
				{
					var (dersAdi, kredi) = dersler[i];
					
					// Ders adına göre dönem belirle
					var dersDonemi = GetDersDonemi(dersAdi, sinifNumarasi, i);
					
					// Bu ders zaten var mı kontrol et
					var mevcutDers = await context.DersProgramlari
						.FirstOrDefaultAsync(d => d.Sinif == sinif && d.Donem == dersDonemi && d.DersAdi == dersAdi && d.OgretmenId == ogretmen.Id);

					if (mevcutDers == null)
					{
						// 3. sınıf için: İlk 4 ders zorunlu (indeks 0-3), sonraki 3 ders seçmeli (indeks 4-6), sonraki 4 ders zorunlu (indeks 7-10), sonraki 3 ders seçmeli (indeks 11-13)
						// 4. sınıf için: İlk 5 ders zorunlu (indeks 0-4), sonraki 3 ders seçmeli (indeks 5-7), sonraki 4 ders zorunlu/seçmeli (indeks 8-11), sonraki 3 ders seçmeli (indeks 12-14)
						// 1. ve 2. sınıflar için tüm dersler zorunlu
						var isSecmeli = false;
						if (sinifNumarasi == 3)
						{
							// 3. sınıf: İlk 4 ders zorunlu (indeks 0-3), sonraki 3 ders seçmeli (indeks 4-6), sonraki 4 ders zorunlu (indeks 7-10), sonraki 3 ders seçmeli (indeks 11-13)
							isSecmeli = (i >= 4 && i <= 6) || (i >= 11 && i <= 13);
						}
						else if (sinifNumarasi == 4)
						{
							// 4. sınıf: İlk 5 ders zorunlu (indeks 0-4), sonraki 3 ders seçmeli (indeks 5-7), sonraki 4 ders zorunlu/seçmeli (indeks 8-11), sonraki 3 ders seçmeli (indeks 12-14)
							isSecmeli = (i >= 5 && i <= 7) || (i >= 12 && i <= 14);
						}

						yeniDersler.Add(new DersProgrami
						{
							Bolum = "Bilgisayar Mühendisliği",
							Sinif = sinif,
							Donem = dersDonemi, // Ders adına göre belirlenen dönem
							DersAdi = dersAdi,
							OgretmenId = ogretmen.Id,
							Gun = gunler[i % gunler.Length],
							Saat = saatler[i % saatler.Length],
							IsSecmeli = isSecmeli,
							Kontenjan = 30,
							Kredi = kredi
						});
					}
				}

				if (yeniDersler.Any())
				{
					context.DersProgramlari.AddRange(yeniDersler);
					await context.SaveChangesAsync();
					logger.LogInformation($"{sinif} için {yeniDersler.Count} yeni ders eklendi (müfredat panelindeki dersler).");
				}
			}

		}

		// Ders adına göre dönem belirleme metodu
		// "I" ile biten dersler Güz (Donem=1), "II" ile biten dersler Bahar (Donem=2)
		// Diğer dersler için sınıf ve indeks bilgisine göre dönem belirle
		private static int GetDersDonemi(string dersAdi, int sinifNumarasi, int dersIndex)
		{
			if (string.IsNullOrWhiteSpace(dersAdi))
				return 1; // Varsayılan Güz

			var dersAdiTrimmed = dersAdi.Trim();

			// "II" ile biten dersler Bahar dönemi (önce "II" kontrolü, sonra "I" kontrolü)
			if (dersAdiTrimmed.EndsWith("II", StringComparison.OrdinalIgnoreCase))
				return 2; // Bahar

			// Özel durumlar: Bazı dersler sadece belirli dönemlerde olabilir
			// 1. Sınıf Güz dersleri (1. Yarıyıl) - "I" ile bitenler ve özel dersler
			var guzDersleri1Sinif = new[] { "Bilgisayar Mühendisliğine Giriş", "Programlamaya Giriş", "Bilişim Teknolojilerine Giriş", "Kimya", "Yabancı Dil I", "Matematik I", "Fizik I" };
			if (sinifNumarasi == 1 && guzDersleri1Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 1; // Güz

			// 1. Sınıf Bahar dersleri (2. Yarıyıl) - "II" ile bitenler ve özel dersler
			var baharDersleri1Sinif = new[] { "Yabancı Dil II", "Matematik II", "Fizik II", "Lineer Cebir", "Ayrık Matematik", "Nesneye Yönelik Programlama" };
			if (sinifNumarasi == 1 && baharDersleri1Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 2; // Bahar

			// "I" ile biten dersler Güz dönemi (yukarıdaki özel durumlar kontrol edildikten sonra)
			if (dersAdiTrimmed.EndsWith("I", StringComparison.OrdinalIgnoreCase))
				return 1; // Güz

			// 2. Sınıf Güz dersleri (3. Yarıyıl)
			var guzDersleri2Sinif = new[] { "Diferansiyel Denklemler", "Sayısal Tasarım", "Veri Yapıları ve Algoritmalar", "Görsel Programlama", "Programlama Dilleri" };
			if (sinifNumarasi == 2 && guzDersleri2Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 1; // Güz

			// 2. Sınıf Bahar dersleri (4. Yarıyıl)
			var baharDersleri2Sinif = new[] { "Olasılık ve İstatistik", "Bilgisayar Organizasyonu ve Tasarım", "Otomata Teorisi", "Web Programlama", "Elektronik Devreler", "Sinyaller ve Sistemler" };
			if (sinifNumarasi == 2 && baharDersleri2Sinif.Any(d => dersAdiTrimmed.IndexOf(d, StringComparison.OrdinalIgnoreCase) >= 0))
				return 2; // Bahar

			// 3. ve 4. sınıf için: İlk yarı dersler Güz, ikinci yarı dersler Bahar
			// 3. sınıf: İlk 7 ders Güz (5. Yarıyıl - indeks 0-6), son 7 ders Bahar (6. Yarıyıl - indeks 7-13)
			// 4. sınıf: İlk 8 ders Güz (7. Yarıyıl - indeks 0-7), son 7 ders Bahar (8. Yarıyıl - indeks 8-14)
			if (sinifNumarasi == 3)
			{
				return dersIndex < 7 ? 1 : 2; // İlk 7 ders Güz, son 7 ders Bahar
			}
			else if (sinifNumarasi == 4)
			{
				return dersIndex < 8 ? 1 : 2; // İlk 8 ders Güz, son 7 ders Bahar
			}

			// Varsayılan: Güz dönemi
			return 1;
		}

		// Seed data öğrencilerini temizle (ogrenci*@obs.local formatındaki tüm öğrenciler)
		private static async Task TemizleSeedDataOgrencileriAsync(ApplicationDbContext context, UserManager<ApplicationUser> userManager, ILogger logger)
		{
			try
			{
				// Tüm ogrenci*@obs.local formatındaki öğrencileri bul
				// EF Core StringComparison ile StartsWith/EndsWith'i çeviremediği için önce çekip sonra filtreliyoruz
				var tumKullanicilar = await context.Users
					.Where(u => u.Email != null)
					.ToListAsync();
				
				var seedOgrenciler = tumKullanicilar
					.Where(u => u.Email != null && 
					           u.Email.StartsWith("ogrenci", StringComparison.OrdinalIgnoreCase) && 
					           u.Email.EndsWith("@obs.local", StringComparison.OrdinalIgnoreCase))
					.ToList();

				if (!seedOgrenciler.Any())
				{
					logger.LogInformation("Silinecek SeedData öğrencisi bulunamadı.");
					return;
				}

				var ogrenciIds = seedOgrenciler.Select(o => o.Id).ToList();
				var silinenSayisi = 0;

				// 1. Öğrencilerin ders kayıtlarını sil (trigger hatası için direkt SQL kullan)
				var dersKayitlari = await context.OgrenciDersKayitlari
					.Where(k => ogrenciIds.Contains(k.StudentId))
					.ToListAsync();
				
				if (dersKayitlari.Any())
				{
					// Direkt SQL komutu ile sil (trigger hatası olmaz)
					var ogrenciIdsString = string.Join(",", ogrenciIds.Select(id => $"'{id}'"));
					await context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDersKayitlari WHERE StudentId IN ({ogrenciIdsString})");
				}

				// 2. Öğrencilerin dönem AGNO kayıtlarını sil (tablo varsa)
				try
				{
					var agnoKayitlari = await context.OgrenciDonemAGNOLari
						.Where(a => ogrenciIds.Contains(a.StudentId))
						.ToListAsync();
					
					if (agnoKayitlari.Any())
					{
						// Direkt SQL komutu ile sil (trigger hatası olmaz)
						var ogrenciIdsString = string.Join(",", ogrenciIds.Select(id => $"'{id}'"));
						await context.Database.ExecuteSqlRawAsync($"DELETE FROM OgrenciDonemAGNOLari WHERE StudentId IN ({ogrenciIdsString})");
					}
				}
				catch (Exception)
				{
					// Tablo yoksa sessizce devam et
				}

				// 3. Öğrenci kullanıcılarını TAMAMEN sil (Identity'den tamamen temizlemek için)
				foreach (var ogrenci in seedOgrenciler)
				{
					try
					{
						// Tüm claims'leri sil
						var claims = await userManager.GetClaimsAsync(ogrenci);
						foreach (var claim in claims)
						{
							await userManager.RemoveClaimAsync(ogrenci, claim);
						}

						// Tüm rollerini kaldır
						var ogrenciRolleri = await userManager.GetRolesAsync(ogrenci);
						if (ogrenciRolleri.Any())
						{
							await userManager.RemoveFromRolesAsync(ogrenci, ogrenciRolleri);
						}

						// Tüm login'lerini sil
						var logins = await userManager.GetLoginsAsync(ogrenci);
						foreach (var login in logins)
						{
							await userManager.RemoveLoginAsync(ogrenci, login.LoginProvider, login.ProviderKey);
						}

						// Sonra kullanıcıyı Identity'den TAMAMEN sil
						var result = await userManager.DeleteAsync(ogrenci);
						if (result.Succeeded)
						{
							silinenSayisi++;
						}
					}
					catch
					{
						// Hata olsa bile devam et
					}
				}

				logger.LogInformation($"{silinenSayisi} SeedData öğrencisi ve tüm kayıtları başarıyla silindi.");
			}
			catch (Exception ex)
			{
				logger.LogError(ex, "SeedData öğrencileri silinirken bir hata oluştu.");
				// Hata olsa bile devam et, uygulama başlatılmaya devam etsin
			}
		}
	}
}



