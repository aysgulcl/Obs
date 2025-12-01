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
			const string studentEmail = "ogrenci@obs.local";

			const string adminPassword = "Admin!12345";
			const string teacherPassword = "Ogretmen!12345";
			const string studentPassword = "Ogrenci!12345";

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
			await SeedSampleCoursesAsync(context, userManager, logger);

				logger.LogInformation("Seed veri başarıyla yüklendi.");
			}
			catch (Exception ex)
			{
				logger.LogError(ex, "Seed veri yüklenirken hata oluştu.");
				throw;
			}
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

			// Müfredat panelindeki gerçek dersler
			var mufredat = new Dictionary<string, List<(string DersAdi, int Kredi)>>
			{
				["1. Sınıf"] = new List<(string, int)>
				{
					("Matematik I", 6),
					("Fizik I", 5),
					("Bilgisayar Bilimlerine Giriş", 4),
					("Programlamaya Giriş", 5),
					("Türk Dili I", 2),
					("İngilizce I", 2),
					("Atatürk İlkeleri ve İnkılap Tarihi I", 2),
					("Temel Elektronik", 4)
				},
				["2. Sınıf"] = new List<(string, int)>
				{
					("Matematik II", 6),
					("Fizik II", 5),
					("Veri Yapıları", 5),
					("Nesne Yönelimli Programlama", 4),
					("Algoritmalar", 3),
					("Lineer Cebir", 3),
					("Türk Dili II", 2),
					("İngilizce II", 2)
				},
				["3. Sınıf"] = new List<(string, int)>
				{
					// Zorunlu dersler (21 kredi)
					("Veritabanı Sistemleri", 4),
					("İşletim Sistemleri", 4),
					("Bilgisayar Ağları", 4),
					("Yazılım Mühendisliği", 3),
					("Staj I", 2),
					("Olasılık ve İstatistik", 4),
					// Seçmeli dersler (6 tane, her biri 3 kredi) - öğrenci 3'ünü seçecek
					("Web Programlama", 3),  // Seçmeli
					("Mobil Programlama", 3),  // Seçmeli
					("Bilgisayar Grafikleri", 3),  // Seçmeli
					("Yapay Zeka Temelleri", 3),  // Seçmeli
					("Veri Madenciliği", 3),  // Seçmeli
					("İnsan Bilgisayar Etkileşimi", 3)  // Seçmeli
				},
				["4. Sınıf"] = new List<(string, int)>
				{
					// Zorunlu dersler (21 kredi)
					("Bitirme Projesi", 6),
					("Yapay Zeka", 4),
					("Makine Öğrenmesi", 4),
					("Staj II", 2),
					("Yazılım Proje Yönetimi", 5),
					// Seçmeli dersler (6 tane, her biri 3 kredi) - öğrenci 3'ünü seçecek
					("Bilgi Güvenliği", 3),  // Seçmeli
					("Dağıtık Sistemler", 3),  // Seçmeli
					("Seçmeli I", 3),  // Seçmeli
					("Seçmeli II", 3),  // Seçmeli
					("Seçmeli III", 3),  // Seçmeli
					("Seçmeli IV", 3)  // Seçmeli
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

				// Her ders için hem Güz hem Bahar döneminde oluştur
				for (int donem = 1; donem <= 2; donem++)
				{
					for (int i = 0; i < dersler.Count; i++)
					{
						var (dersAdi, kredi) = dersler[i];
						
						// Bu ders zaten var mı kontrol et
						var mevcutDers = await context.DersProgramlari
							.FirstOrDefaultAsync(d => d.Sinif == sinif && d.Donem == donem && d.DersAdi == dersAdi && d.OgretmenId == ogretmen.Id);

						if (mevcutDers == null)
						{
							// 3. sınıf için: İlk 6 ders zorunlu, son 6 ders seçmeli
							// 4. sınıf için: İlk 5 ders zorunlu, son 6 ders seçmeli
							// 1. ve 2. sınıflar için tüm dersler zorunlu
							var isSecmeli = false;
							if (sinifNumarasi == 3)
							{
								// 3. sınıf: İlk 6 ders zorunlu (indeks 0-5), son 6 ders seçmeli (indeks 6-11)
								isSecmeli = i >= 6;
							}
							else if (sinifNumarasi == 4)
							{
								// 4. sınıf: İlk 5 ders zorunlu (indeks 0-4), son 6 ders seçmeli (indeks 5-10)
								isSecmeli = i >= 5;
							}

							yeniDersler.Add(new DersProgrami
							{
								Bolum = "Bilgisayar Mühendisliği",
								Sinif = sinif,
								Donem = donem,
								DersAdi = dersAdi,
								OgretmenId = ogretmen.Id,
								Gun = gunler[(i + donem) % gunler.Length],
								Saat = saatler[i % saatler.Length],
								IsSecmeli = isSecmeli,
								Kontenjan = 30,
								Kredi = kredi
							});
						}
					}
				}

				if (yeniDersler.Any())
				{
					context.DersProgramlari.AddRange(yeniDersler);
					await context.SaveChangesAsync();
					logger.LogInformation($"{sinif} için {yeniDersler.Count} yeni ders eklendi (müfredat panelindeki dersler).");
				}
			}

			// Öğrenci kayıtları için kontrol - her ders için kayıtları kontrol et
			logger.LogInformation("Öğrenci kayıtları kontrol ediliyor...");
			await SeedStudentEnrollmentsAsync(context, userManager, logger);
		}

		private static async Task SeedStudentEnrollmentsAsync(ApplicationDbContext context, UserManager<ApplicationUser> userManager, ILogger logger)
		{
			// Eski dummy dersleri filtrele (Ders 1.2, 1.3, 2.1 gibi)
			var tumDersler = await context.DersProgramlari.ToListAsync();
			var sampleCourses = tumDersler
				.Where(d => !d.DersAdi.StartsWith("Ders ") && 
				           !(d.DersAdi.Length <= 5 && System.Text.RegularExpressions.Regex.IsMatch(d.DersAdi, @"^\d+\.\d+$")))
				.ToList();
			var siniflar = new[] { "1. Sınıf", "2. Sınıf", "3. Sınıf", "4. Sınıf" };

			logger.LogInformation("Öğrenci kayıtları ekleniyor...");

			var students = new List<ApplicationUser>();
			const string studentPassword = "Ogrenci!12345";
			const string studentRoleName = "Ogrenci";
			
			// Tüm öğrencileri tek bir yerde oluştur
			// 1. ogrenci@obs.local (özel öğrenci)
			var studentEmail = "ogrenci@obs.local";
			var studentUser = await userManager.FindByEmailAsync(studentEmail);
			if (studentUser == null)
			{
				studentUser = new ApplicationUser
				{
					UserName = studentEmail,
					Email = studentEmail,
					EmailConfirmed = true,
					IsApproved = true,
					Bolum = "Bilgisayar Mühendisliği",
					Sinif = "1. Sınıf"
				};
				var studentCreate = await userManager.CreateAsync(studentUser, studentPassword);
				if (!studentCreate.Succeeded)
				{
					throw new Exception("Ogrenci kullanici olusturulamadi: " + string.Join(", ", studentCreate.Errors.Select(e => e.Description)));
				}
			}
			else
			{
				// Mevcut öğrenci için de Sinif ve Bolum bilgilerini güncelle
				if (string.IsNullOrWhiteSpace(studentUser.Bolum))
				{
					studentUser.Bolum = "Bilgisayar Mühendisliği";
				}
				if (string.IsNullOrWhiteSpace(studentUser.Sinif))
				{
					studentUser.Sinif = "1. Sınıf";
				}
				await userManager.UpdateAsync(studentUser);
			}
			studentUser.LockoutEnd = null;
			studentUser.AccessFailedCount = 0;
			await userManager.UpdateAsync(studentUser);
			if (!await userManager.IsInRoleAsync(studentUser, studentRoleName))
			{
				await userManager.AddToRoleAsync(studentUser, studentRoleName);
			}
			students.Add(studentUser);

			// 2. ogrenci01@obs.local - ogrenci40@obs.local (40 öğrenci)
			for (int i = 1; i <= 40; i++)
			{
				var email = $"ogrenci{i:00}@obs.local";
				var existing = await userManager.FindByEmailAsync(email);
				if (existing == null)
				{
					existing = new ApplicationUser
					{
						UserName = email,
						Email = email,
						EmailConfirmed = true,
						IsApproved = true,
						Bolum = "Bilgisayar Mühendisliği",
						Sinif = siniflar[i % siniflar.Length]
					};
					await userManager.CreateAsync(existing, studentPassword);
					await userManager.AddToRoleAsync(existing, studentRoleName);
				}
				else
				{
					// Mevcut öğrenci için de Sinif ve Bolum bilgilerini güncelle
					if (string.IsNullOrWhiteSpace(existing.Bolum))
					{
						existing.Bolum = "Bilgisayar Mühendisliği";
					}
					if (string.IsNullOrWhiteSpace(existing.Sinif))
					{
						existing.Sinif = siniflar[i % siniflar.Length];
					}
					await userManager.UpdateAsync(existing);
				}
				existing.LockoutEnd = null;
				existing.AccessFailedCount = 0;
				await userManager.UpdateAsync(existing);
				if (!await userManager.IsInRoleAsync(existing, studentRoleName))
				{
					await userManager.AddToRoleAsync(existing, studentRoleName);
				}
				students.Add(existing);
			}

			// Mevcut akademik yıl ve dönem
			var simdikiAy = DateTime.UtcNow.Month;
			var simdikiYil = DateTime.UtcNow.Year;
			var mevcutYil = simdikiAy >= 8 ? simdikiYil : simdikiYil - 1; // Ağustos ve sonrası yeni yıl başlar
			var mevcutDonem = (simdikiAy >= 2 && simdikiAy <= 7) ? 2 : 1; // Şubat-Temmuz: Bahar, Ağustos-Ocak: Güz

			// Mevcut dönem için otomatik kayıt yapılmayacak - öğrenciler manuel seçecek
			var eklenenKayitSayisi = 0;

			// Her sınıf için geçmiş dönemler oluştur
			foreach (var sinif in siniflar)
			{
				var sinifNumarasi = Array.IndexOf(siniflar, sinif) + 1; // 1, 2, 3, 4
				var sinifOgrencileri = students.Where(s => s.Sinif == sinif).ToList();
				
				// Her öğrenci için geçmiş dönemler oluştur
				foreach (var student in sinifOgrencileri)
				{
					// Öğrencinin sınıfına göre geçmiş yıl sayısı
					// 4. sınıf: 3 yıl önce başlamış (6 dönem geçmiş)
					// 3. sınıf: 2 yıl önce başlamış (4 dönem geçmiş)
					// 2. sınıf: 1 yıl önce başlamış (2 dönem geçmiş)
					// 1. sınıf: Yeni başlamış (0 dönem geçmiş)
					var gecmisYilSayisi = sinifNumarasi - 1;
					var toplamGecmisDonem = gecmisYilSayisi * 2; // Her yıl 2 dönem (Güz + Bahar)
					
					// Geçmiş dönemleri oluştur (en eski dönemden başlayarak)
					for (int donemIndex = 0; donemIndex < toplamGecmisDonem; donemIndex++)
					{
						// Hangi yıl ve dönem olduğunu hesapla
						// donemIndex 0: En eski yılın Güz dönemi
						// donemIndex 1: En eski yılın Bahar dönemi
						// donemIndex 2: İkinci yılın Güz dönemi
						// ...
						var yilOffset = donemIndex / 2; // Kaç yıl önce
						var donemNumarasi = (donemIndex % 2) + 1; // 1 = Güz, 2 = Bahar
						
						var gecmisYil = mevcutYil - gecmisYilSayisi + yilOffset;
						
						// Bu dönem için hangi sınıfın derslerini alacağız?
						// Öğrenci 1. sınıfta başladı, şu an sinifNumarasi. sınıfta
						// donemIndex 0-1: 1. sınıf dersleri
						// donemIndex 2-3: 2. sınıf dersleri
						// donemIndex 4-5: 3. sınıf dersleri
						// ...
						var oDonemdekiSinif = (donemIndex / 2) + 1; // 1, 2, 3, 4
						var oDonemdekiSinifAdi = siniflar[oDonemdekiSinif - 1];
						
						// Bu dönem için dersleri bul
						var donemDersleri = sampleCourses
							.Where(c => c.Sinif == oDonemdekiSinifAdi && c.Donem == donemNumarasi)
							.ToList();

						foreach (var course in donemDersleri)
						{
							// Bu öğrenci bu derse zaten kayıtlı mı kontrol et
							var mevcutKayit = await context.OgrenciDersKayitlari
								.FirstOrDefaultAsync(k => k.StudentId == student.Id && 
									k.DersProgramiId == course.Id && 
									k.AkademikYil == gecmisYil && 
									k.Donem == donemNumarasi);

							if (mevcutKayit == null)
							{
								// Öğrenci performansına göre not belirle (öğrenci ID'sine göre tutarlı)
								var studentSeed = student.Id.GetHashCode() + donemIndex;
								var studentRandom = new Random(studentSeed);
								
								// Öğrenci performans seviyesi (0-100)
								var performans = studentRandom.Next(0, 100);
								
								// Performansa göre harf notu belirle
								string harfNotu;
								if (performans >= 90) harfNotu = "AA";
								else if (performans >= 80) harfNotu = "BA";
								else if (performans >= 70) harfNotu = "BB";
								else if (performans >= 60) harfNotu = "CB";
								else if (performans >= 50) harfNotu = "CC";
								else if (performans >= 40) harfNotu = "DC";
								else if (performans >= 30) harfNotu = "DD";
								else harfNotu = "FF";

								// Vize ve Final notlarını hesapla (Harf notuna göre)
								int vizeNot, finalNot, hamNot;
								switch (harfNotu)
								{
									case "AA":
										vizeNot = studentRandom.Next(85, 100);
										finalNot = studentRandom.Next(85, 100);
										break;
									case "BA":
										vizeNot = studentRandom.Next(75, 90);
										finalNot = studentRandom.Next(75, 90);
										break;
									case "BB":
										vizeNot = studentRandom.Next(65, 80);
										finalNot = studentRandom.Next(65, 80);
										break;
									case "CB":
										vizeNot = studentRandom.Next(55, 70);
										finalNot = studentRandom.Next(55, 70);
										break;
									case "CC":
										vizeNot = studentRandom.Next(45, 60);
										finalNot = studentRandom.Next(45, 60);
										break;
									case "DC":
										vizeNot = studentRandom.Next(35, 50);
										finalNot = studentRandom.Next(35, 50);
										break;
									case "DD":
										vizeNot = studentRandom.Next(25, 40);
										finalNot = studentRandom.Next(25, 40);
										break;
									default: // FF
										vizeNot = studentRandom.Next(0, 50);
										finalNot = studentRandom.Next(0, 50);
										break;
								}

								// Ham not hesapla (Vize %40 + Final %60)
								hamNot = (int)Math.Round(vizeNot * 0.4 + finalNot * 0.6);

								// Final notu 50'nin altındaysa FF
								if (finalNot < 50)
								{
									harfNotu = "FF";
								}

								var kayit = new OgrenciDersKaydi
								{
									StudentId = student.Id,
									DersProgramiId = course.Id,
									AkademikYil = gecmisYil,
									Donem = donemNumarasi,
									IsSecmeli = course.IsSecmeli,
									Kredi = course.Kredi,
									VizeNot = vizeNot,
									FinalNot = finalNot,
									HamNot = hamNot,
									HarfNotu = harfNotu,
									Durum = harfNotu == "FF" ? "Kaldı" : "Geçti",
									KayitTarihi = DateTime.UtcNow.AddMonths(-(toplamGecmisDonem - donemIndex) * 6)
								};

								context.OgrenciDersKayitlari.Add(kayit);
								eklenenKayitSayisi++;
							}
						}
					}
				}
			}

			// Mevcut dönem için otomatik kayıt YAPILMAYACAK
			// Öğrenciler derslerini manuel olarak seçecekler (zorunlu dersler dahil)
			// Bu sayede hem mevcut öğrenciler hem de yeni öğrenciler için aynı mantık geçerli olacak
			logger.LogInformation("Mevcut dönem için otomatik ders kaydı yapılmıyor. Öğrenciler derslerini manuel olarak seçecekler (zorunlu dersler dahil).");

			if (eklenenKayitSayisi > 0)
			{
				await context.SaveChangesAsync();
				logger.LogInformation($"{eklenenKayitSayisi} yeni öğrenci ders kaydı eklendi (geçmiş dönemler dahil).");
			}
			else
			{
				logger.LogInformation("Tüm öğrenciler derslere kayıtlı.");
			}
		}
	}
}



