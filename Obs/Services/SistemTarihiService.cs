using Obs.Data;
using Obs.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace Obs.Services
{
	public class SistemTarihiService
	{
		private readonly ApplicationDbContext _context;
		private readonly UserManager<ApplicationUser> _userManager;
		private const int GuzBaslangicGun = 15;
		private const int GuzBaslangicAy = 9; // Eylül
		private const int GuzBitisGun = 15;
		private const int GuzBitisAy = 1; // Ocak
		private const int BaharBaslangicGun = 15;
		private const int BaharBaslangicAy = 2; // Şubat
		private const int BaharBitisGun = 15;
		private const int BaharBitisAy = 6; // Haziran

		public SistemTarihiService(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
		{
			_context = context;
			_userManager = userManager;
		}

		// Sistem tarihini al (yoksa gerçek tarihi döndür)
		public async Task<DateTime> GetSistemTarihiAsync()
		{
			var sistemTarihi = await _context.SistemTarihleri
				.OrderByDescending(s => s.GuncellemeTarihi)
				.FirstOrDefaultAsync();

			return sistemTarihi?.Tarih ?? DateTime.Now;
		}

		// Sistem tarihini ayarla
		public async Task SetSistemTarihiAsync(DateTime tarih, string? aciklama = null)
		{
			// Mevcut aktif dönemi al (dönem değişikliğini kontrol etmek için)
			var (eskiYil, eskiDonem) = await GetAktifDonemAsync();
			
			// Mevcut kayıtları pasif yap (sadece bir aktif tarih olmalı)
			var mevcutKayitlar = await _context.SistemTarihleri.ToListAsync();
			foreach (var kayit in mevcutKayitlar)
			{
				_context.SistemTarihleri.Remove(kayit);
			}

			// Yeni tarihi ekle
			var yeniTarih = new SistemTarihi
			{
				Tarih = tarih,
				Aciklama = aciklama,
				GuncellemeTarihi = DateTime.UtcNow,
				SonSinifGuncellemeTarihi = null // Yeni tarih ayarlandığında sınıf güncelleme tarihini sıfırla
			};

			_context.SistemTarihleri.Add(yeniTarih);
			await _context.SaveChangesAsync();
			
			// Yeni aktif dönemi al
			var (yeniYil, yeniDonem) = GetAktifDonem(tarih);
			
			// Dönem değişti mi kontrol et (Güz'den Bahar'a veya Bahar'dan Güz'e)
			if (eskiYil != yeniYil || eskiDonem != yeniDonem)
			{
				// Dönem değişti, tüm sınav tarihlerini sil
				var tumSinavTarihleri = await _context.SinavTarihleri.ToListAsync();
				_context.SinavTarihleri.RemoveRange(tumSinavTarihleri);
				await _context.SaveChangesAsync();
			}
		}

		// Sistem tarihine göre aktif dönemi hesapla
		public async Task<(int AkademikYil, int Donem)> GetAktifDonemAsync()
		{
			var sistemTarihi = await GetSistemTarihiAsync();
			return GetAktifDonem(sistemTarihi);
		}

		// Verilen tarihe göre aktif dönemi hesapla
		public (int AkademikYil, int Donem) GetAktifDonem(DateTime tarih)
		{
			var yil = tarih.Year;
			var ay = tarih.Month;
			var gun = tarih.Day;

			// Güz dönemi: Eylül 15 - Ocak 15 (sonraki yıl)
			// Bahar dönemi: Şubat 15 - Haziran 15

			// Eylül 15'ten sonra veya Ocak 15'ten önce -> Güz dönemi
			if ((ay == GuzBaslangicAy && gun >= GuzBaslangicGun) || (ay == 10) || (ay == 11) || (ay == 12) || (ay == GuzBitisAy && gun < GuzBitisGun))
			{
				// Eylül 15'ten sonra, Ekim, Kasım, Aralık -> Güz dönemi (aynı akademik yıl)
				// Ocak 15'ten önce -> Güz dönemi (önceki akademik yıl)
				if (ay == GuzBitisAy)
				{
					return (yil - 1, 1); // Güz dönemi, önceki akademik yıl
				}
				return (yil, 1); // Güz dönemi
			}

			// Şubat 15'ten sonra veya Haziran 15'ten önce -> Bahar dönemi
			if ((ay == BaharBaslangicAy && gun >= BaharBaslangicGun) || (ay == 3) || (ay == 4) || (ay == 5) || (ay == BaharBitisAy && gun < BaharBitisGun))
			{
				// Şubat 15'ten sonra -> Bahar dönemi (önceki akademik yılın devamı)
				// Akademik yıl: Eylül'den başlar, bu yüzden Şubat'ta hala önceki akademik yıldayız
				return (yil - 1, 2); // Bahar dönemi, önceki akademik yıl
			}

			// Haziran 15'ten sonra ve Eylül 15'ten önce -> Yaz tatili, son dönem Bahar
			if ((ay == BaharBitisAy && gun >= BaharBitisGun) || (ay == 7) || (ay == 8) || (ay == GuzBaslangicAy && gun < GuzBaslangicGun))
			{
				// Son dönem Bahar dönemi (önceki akademik yıl)
				return (yil - 1, 2);
			}

			// Varsayılan: Güz dönemi
			return (yil, 1);
		}

		// Dönem başlangıç/bitiş tarihlerine göre otomatik sınıf güncelleme kontrolü
		public async Task<bool> CheckAndUpdateOgrenciSiniflariAsync()
		{
			var sistemTarihiKayit = await _context.SistemTarihleri
				.OrderByDescending(s => s.GuncellemeTarihi)
				.FirstOrDefaultAsync();

			if (sistemTarihiKayit == null)
				return false;

			var sistemTarihi = sistemTarihiKayit.Tarih;
			var (aktifYil, aktifDonem) = await GetAktifDonemAsync();

			// Yeni bir Güz dönemi başladığında (sistem tarihi Güz dönemine geçtiğinde) sınıfları güncelle
			// ÖNEMLİ: Sadece Güz döneminde ve daha önce bu akademik yıl için güncelleme yapılmadıysa güncelle
			if (aktifDonem == 1) // Güz dönemi
			{
				// Son güncelleme tarihi kontrolü - eğer bu akademik yıl için zaten güncelleme yapıldıysa tekrar yapma
				if (sistemTarihiKayit.SonSinifGuncellemeTarihi.HasValue)
				{
					var sonGuncelleme = sistemTarihiKayit.SonSinifGuncellemeTarihi.Value;
					var (sonGuncellemeYil, sonGuncellemeDonem) = GetAktifDonem(sonGuncelleme);
					
					// Eğer son güncelleme bu akademik yılın Güz döneminde yapıldıysa tekrar yapma
					if (sonGuncellemeYil == aktifYil && sonGuncellemeDonem == 1)
					{
						return false;
					}
				}

				// Sınıfları güncelle
				var guncellendi = await UpdateOgrenciSiniflariAsync();
				
				if (guncellendi)
				{
					// Son güncelleme tarihini kaydet
					sistemTarihiKayit.SonSinifGuncellemeTarihi = sistemTarihi;
					await _context.SaveChangesAsync();
				}

				return guncellendi;
			}

			return false;
		}

		// Öğrencinin bir sınıfın her iki dönemini de tamamlayıp tamamlamadığını kontrol et
		// Öğrenci o sınıfın Güz ve Bahar dönemlerinden ders almış ve harf notları almış olmalı
		private bool SinifinHerIkiDoneminiTamamlamisMi(string studentId, string sinif)
		{
			// Öğrencinin bu sınıfın Güz ve Bahar dönemlerindeki derslerini alıp almadığını kontrol et
			var tumKayitlar = _context.OgrenciDersKayitlari
				.Where(k => k.StudentId == studentId && 
				           !string.IsNullOrEmpty(k.HarfNotu) && 
				           k.HarfNotu != "-" && 
				           k.HarfNotu != "M" && 
				           k.HarfNotu != "G")
				.ToList();

			if (!tumKayitlar.Any())
				return false;

			// Bu sınıfın ders programlarını getir
			var sinifDersProgramiIds = _context.DersProgramlari
				.Where(d => d.Sinif == sinif)
				.Select(d => d.Id)
				.ToList();

			if (!sinifDersProgramiIds.Any())
				return false;

			// Bu sınıfın derslerinden alınan kayıtları filtrele
			var sinifKayitlari = tumKayitlar
				.Where(k => sinifDersProgramiIds.Contains(k.DersProgramiId))
				.ToList();

			if (!sinifKayitlari.Any())
				return false;

			// Ders programı bilgilerini getir (dönem bilgisi için)
			var dersProgramiIds = sinifKayitlari.Select(k => k.DersProgramiId).Distinct().ToList();
			var dersProgramlari = _context.DersProgramlari
				.Where(d => dersProgramiIds.Contains(d.Id))
				.ToList();

			var dersMap = dersProgramlari.ToDictionary(d => d.Id, d => d);

			// Bu sınıfın Güz döneminden en az bir ders alınmış ve harf notu almış mı?
			var guzDonemindenDersAlinmis = sinifKayitlari.Any(k => 
				dersMap.ContainsKey(k.DersProgramiId) && 
				dersMap[k.DersProgramiId].Donem == 1);

			// Bu sınıfın Bahar döneminden en az bir ders alınmış ve harf notu almış mı?
			var baharDonemindenDersAlinmis = sinifKayitlari.Any(k => 
				dersMap.ContainsKey(k.DersProgramiId) && 
				dersMap[k.DersProgramiId].Donem == 2);

			// Her iki dönemden de en az birer ders alınmış ve harf notu almış olmalı
			return guzDonemindenDersAlinmis && baharDonemindenDersAlinmis;
		}

		// Öğrenci sınıflarını güncelle (yeni akademik yıl başladığında)
		private async Task<bool> UpdateOgrenciSiniflariAsync()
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
				bool donemTekrarGerekli = CheckDonemTekrar(ogrenci.Id);
				
				// Dönem tekrarı durumunu güncelle
				if (ogrenci.DönemTekrarıGerekiyor != donemTekrarGerekli)
				{
					ogrenci.DönemTekrarıGerekiyor = donemTekrarGerekli;
				}

				// ÖNEMLİ: Öğrencinin mevcut sınıfın her iki dönemini de tamamlamış olması gerekiyor
				var sinifinHerIkiDoneminiTamamlamis = SinifinHerIkiDoneminiTamamlamisMi(ogrenci.Id, eskiSinif);
				
				if (!sinifinHerIkiDoneminiTamamlamis)
				{
					// Sınıfın her iki dönemi tamamlanmamışsa sınıf güncellemesi yapma
					continue;
				}

				// Dönem tekrarı gerekiyorsa, sınıf tekrarına kalıp kalmadığını kontrol et
				if (donemTekrarGerekli)
				{
					// Çapraza kalma kontrolü
					var caprazaKaldiMi = CheckCaprazaKalma(ogrenci.Id);
					
					if (caprazaKaldiMi)
					{
						// Çapraza kalma durumu: Sınıf artar ama DönemTekrarıGerekiyor = true kalır
						// Normal sınıf geçişi yapılır (bir üst sınıfa geçer)
					}
					else
					{
						// Aynı sınıfta iki dönem üst üste 2 altında → Sınıf tekrarı (sınıf değişmez)
						// Son 2 dönemin sınıf bilgilerini al
						var sonIkiDonemSiniflari = GetSonIkiDonemSiniflari(ogrenci.Id);
						
						if (sonIkiDonemSiniflari.Count == 2)
						{
							var sonDonemSinifi = sonIkiDonemSiniflari[0];
							var oncekiDonemSinifi = sonIkiDonemSiniflari[1];
							
							// Aynı sınıfta iki dönem üst üste 2 altında → Sınıf tekrarı (sınıf değişmez)
							if (!string.IsNullOrEmpty(sonDonemSinifi) && !string.IsNullOrEmpty(oncekiDonemSinifi) && 
							    sonDonemSinifi == oncekiDonemSinifi)
							{
								// Sınıf değişmez, öğrenci aynı sınıfı tekrar eder
								// DönemTekrarıGerekiyor zaten true olarak ayarlandı
								continue;
							}
						}
						else
						{
							// Sınıf bilgisi bulunamadıysa, güvenli tarafta kal ve sınıf değiştirme
							continue;
						}
					}
				}
				// Eğer dönem tekrarı gerekmemişse, normal sınıf geçişi yapılır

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
					// ÖNEMLİ: Ortalama (AGNO) değerini koru, sıfırlama
					// UserManager.UpdateAsync kullanarak güncelle
					await _userManager.UpdateAsync(ogrenci);
					guncellenenSayisi++;
				}
				else if (!string.IsNullOrEmpty(yeniSinif))
				{
					ogrenci.Sinif = yeniSinif;
					// ÖNEMLİ: Ortalama (AGNO) değerini koru, sıfırlama
					// UserManager.UpdateAsync kullanarak güncelle
					await _userManager.UpdateAsync(ogrenci);
					guncellenenSayisi++;
				}
			}

			// SaveChangesAsync çağrısını kaldırdık çünkü UserManager.UpdateAsync zaten değişiklikleri kaydediyor
			if (guncellenenSayisi > 0)
			{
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

			// Son 2 dönemdeki kümülatif AGNO'ları ve sınıfları hesapla
			// Her dönem sonunda, o döneme kadar olan TÜM derslerden AGNO hesaplanır
			var sonIkiDonemBilgileri = new List<(double AGNO, string? Sinif)>();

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
					
					var harfNotuPuan = HarfNotuToPuan(kayit.HarfNotu);
					if (harfNotuPuan.HasValue)
					{
						toplamPuan += harfNotuPuan.Value * kayit.Kredi;
						toplamKredi += kayit.Kredi;
					}
				}

				var kumulatifAGNO = toplamKredi > 0 ? Math.Round(toplamPuan / toplamKredi, 2, MidpointRounding.AwayFromZero) : 0.0;
				
				// En çok ders alınan sınıfı bul
				var donemSinifi = sinifSayilari.Any() 
					? sinifSayilari.OrderByDescending(s => s.Value).First().Key 
					: null;
				
				sonIkiDonemBilgileri.Add((kumulatifAGNO, donemSinifi));
			}

			// MADDE 29: Son iki dönemdeki kümülatif AGNO'ların ikisi de < 2.00 ise başarısız
			if (sonIkiDonemBilgileri.Count == 2)
			{
				var sonDonem = sonIkiDonemBilgileri[0];
				var oncekiDonem = sonIkiDonemBilgileri[1];
				
				// Her iki dönemde de kümülatif AGNO < 2.00 ise dönem tekrarı gerekiyor
				if (sonDonem.AGNO < 2.00 && oncekiDonem.AGNO < 2.00)
				{
					// Aynı sınıfta mı farklı sınıflarda mı kontrol et
					// Aynı sınıfta ise → Sınıf tekrarı (sınıf değişmez)
					// Farklı sınıflarda ise → Çapraza kalır (sınıf artar ama bir önceki sınıfın FF derslerini vermek zorunda)
					// Her iki durumda da DönemTekrarıGerekiyor = true olur
					return true;
				}
			}

			return false;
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

		// Dönem adını getir
		public string GetDonemAd(int donem)
		{
			return donem == 1 ? "Güz" : "Bahar";
		}
	}
}

