using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Obs.Models;
using Microsoft.Data.SqlClient;

namespace Obs.Data
{
	public class ApplicationDbContext : IdentityDbContext<ApplicationUser, IdentityRole, string>
	{
		public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
			: base(options)
		{
		}

		public DbSet<DersProgrami> DersProgramlari { get; set; }
		public DbSet<OgrenciDersKaydi> OgrenciDersKayitlari { get; set; }
		public DbSet<DersKayitZamani> DersKayitZamanlari { get; set; }
		public DbSet<AktifDonem> AktifDonemler { get; set; }
		public DbSet<OgrenciDonemAGNO> OgrenciDonemAGNOLari { get; set; }
		public DbSet<SistemTarihi> SistemTarihleri { get; set; }
		public DbSet<SinavTarihi> SinavTarihleri { get; set; }
		public DbSet<Ogrenci> Ogrenciler { get; set; }
		public DbSet<Ogretmen> Ogretmenler { get; set; }
		public DbSet<SinifDonem> SinifDonemler { get; set; }

		protected override void OnModelCreating(ModelBuilder builder)
		{
			base.OnModelCreating(builder);

			// Identity varsayılan tablo adlarını Türkçe isimlere eşle
			builder.Entity<ApplicationUser>().ToTable("Kullanicilar");
			builder.Entity<IdentityRole>().ToTable("Roller");
			builder.Entity<IdentityUserRole<string>>().ToTable("KullaniciRolleri");
			builder.Entity<IdentityUserClaim<string>>().ToTable("KullaniciTalepleri");
			builder.Entity<IdentityUserLogin<string>>().ToTable("KullaniciGirisleri");
			builder.Entity<IdentityRoleClaim<string>>().ToTable("RolTalepleri");

			// DersProgrami tablo adı
			builder.Entity<DersProgrami>().ToTable("DersProgramlari");
			
			// OgrenciDersKayitlari tablosunda trigger olduğunu belirt (OUTPUT clause kullanımını engellemek için)
			// Migration dosyasında tanımlı trigger: TRG_PreventRequiredCourseModification
			builder.Entity<OgrenciDersKaydi>().ToTable("OgrenciDersKayitlari", tb => tb.HasTrigger("TRG_PreventRequiredCourseModification"));
			
			builder.Entity<DersKayitZamani>().ToTable("DersKayitZamanlari");
			builder.Entity<AktifDonem>().ToTable("AktifDonemler");
			builder.Entity<OgrenciDonemAGNO>().ToTable("OgrenciDonemAGNOLari");
			
			// AktifDonemler için composite unique index (AkademikYil + Donem)
			// Böylece her dönem için tek bir aktif kayıt olur
			builder.Entity<AktifDonem>()
				.HasIndex(a => new { a.AkademikYil, a.Donem })
				.IsUnique();
			
			// DersKayitZamanlari için composite unique index (AkademikYil + Donem)
			// Böylece her dönem için tek bir kayıt zamanı olur
			builder.Entity<DersKayitZamani>()
				.HasIndex(d => new { d.AkademikYil, d.Donem })
				.IsUnique();
			builder.Entity<SistemTarihi>().ToTable("SistemTarihleri");
			builder.Entity<SinavTarihi>().ToTable("SinavTarihleri");
			builder.Entity<Ogrenci>().ToTable("Ogrenciler");
			builder.Entity<Ogretmen>().ToTable("Ogretmenler");
			builder.Entity<SinifDonem>().ToTable("SinifDonemler");
			
			// Ogrenci için foreign key ve unique constraint
			builder.Entity<Ogrenci>()
				.HasOne(o => o.User)
				.WithMany()
				.HasForeignKey(o => o.UserId)
				.OnDelete(DeleteBehavior.Cascade);
			
			builder.Entity<Ogrenci>()
				.HasIndex(o => o.UserId)
				.IsUnique();
			
			builder.Entity<Ogrenci>()
				.HasIndex(o => o.OgrenciNo)
				.IsUnique();
			
			// Ogretmen için foreign key ve unique constraint
			builder.Entity<Ogretmen>()
				.HasOne(o => o.User)
				.WithMany()
				.HasForeignKey(o => o.UserId)
				.OnDelete(DeleteBehavior.Cascade);
			
			builder.Entity<Ogretmen>()
				.HasIndex(o => o.UserId)
				.IsUnique();
			
			// SinifDonem için unique constraint (Sinif + AkademikYil + Donem)
			builder.Entity<SinifDonem>()
				.HasIndex(s => new { s.Sinif, s.AkademikYil, s.Donem })
				.IsUnique();
			
			// OgrenciDersKaydi için foreign key (StudentId -> Kullanicilar)
			builder.Entity<OgrenciDersKaydi>()
				.HasOne(o => o.Student)
				.WithMany()
				.HasForeignKey(o => o.StudentId)
				.OnDelete(DeleteBehavior.Restrict); // Öğrenci silinirse kayıtlar silinmesin
			
			// DersProgrami için foreign key (OgretmenId -> Kullanicilar)
			builder.Entity<DersProgrami>()
				.HasOne(d => d.Ogretmen)
				.WithMany()
				.HasForeignKey(d => d.OgretmenId)
				.OnDelete(DeleteBehavior.Restrict); // Öğretmen silinirse dersler silinmesin
			
			// OgrenciDonemAGNO için foreign key ve unique constraint
			builder.Entity<OgrenciDonemAGNO>()
				.HasOne(o => o.Student)
				.WithMany()
				.HasForeignKey(o => o.StudentId)
				.OnDelete(DeleteBehavior.Cascade); // Öğrenci silinirse AGNO kayıtları silinsin
			
			builder.Entity<OgrenciDonemAGNO>()
				.HasIndex(o => new { o.StudentId, o.AkademikYil, o.Donem })
				.IsUnique();
			
			// OgrenciDonemAGNO için precision ayarı
			builder.Entity<OgrenciDonemAGNO>()
				.Property(o => o.AGNO)
				.HasPrecision(4, 2);
			
			// OgrenciDersKaydi -> DersProgrami foreign key (zaten model'de var ama explicit tanımlayalım)
			builder.Entity<OgrenciDersKaydi>()
				.HasOne(o => o.DersProgrami)
				.WithMany()
				.HasForeignKey(o => o.DersProgramiId)
				.OnDelete(DeleteBehavior.Restrict); // Ders silinirse kayıtlar silinmesin
			
			// OgrenciDersKaydi -> DersKayitZamani composite foreign key (AkademikYil + Donem)
			// Bu, ER diyagramında bağlantıyı göstermek için mantıksal referans
			// Not: SQL Server composite FK için unique index gerekli (yukarıda eklendi)
			builder.Entity<OgrenciDersKaydi>()
				.HasOne<DersKayitZamani>()
				.WithMany()
				.HasForeignKey(o => new { o.AkademikYil, o.Donem })
				.HasPrincipalKey(d => new { d.AkademikYil, d.Donem })
				.OnDelete(DeleteBehavior.NoAction); // Lookup tablosu, silme işlemi yok
			
			// OgrenciDonemAGNO -> AktifDonem composite foreign key (AkademikYil + Donem)
			// Bu, ER diyagramında bağlantıyı göstermek için mantıksal referans
			builder.Entity<OgrenciDonemAGNO>()
				.HasOne<AktifDonem>()
				.WithMany()
				.HasForeignKey(o => new { o.AkademikYil, o.Donem })
				.HasPrincipalKey(a => new { a.AkademikYil, a.Donem })
				.OnDelete(DeleteBehavior.NoAction); // Lookup tablosu, silme işlemi yok
			
			// SinavTarihi -> DersProgrami foreign key (zaten model'de var ama explicit tanımlayalım)
			builder.Entity<SinavTarihi>()
				.HasOne(s => s.DersProgrami)
				.WithMany()
				.HasForeignKey(s => s.DersProgramiId)
				.OnDelete(DeleteBehavior.Cascade); // Ders silinirse sınav tarihleri de silinsin
			
			// ApplicationUser için precision ayarı
			builder.Entity<ApplicationUser>()
				.Property(u => u.Ortalama)
				.HasPrecision(4, 2);
		}

		// Trigger'ları handle etmek için SaveChanges metodunu override et
		// SQL Server trigger'ları OUTPUT clause kullanımını engellediği için
		// SaveChanges metodunu override edip trigger hatalarını handle ediyoruz
		public override int SaveChanges(bool acceptAllChangesOnSuccess)
		{
			try
			{
				// OUTPUT clause kullanımını engellemek için acceptAllChangesOnSuccess = false kullan
				// Bu, Entity Framework Core'un OUTPUT clause kullanmasını engeller
				var result = base.SaveChanges(false);
				if (acceptAllChangesOnSuccess)
				{
					ChangeTracker.AcceptAllChanges();
				}
				return result;
			}
			catch (DbUpdateException ex) when (ex.InnerException is SqlException sqlEx && 
				(sqlEx.Message.Contains("trigger", StringComparison.OrdinalIgnoreCase) || 
				 sqlEx.Message.Contains("OUTPUT clause", StringComparison.OrdinalIgnoreCase) ||
				 sqlEx.Message.Contains("database triggers", StringComparison.OrdinalIgnoreCase)))
			{
				// Trigger hatası durumunda, OUTPUT clause kullanmadan tekrar dene
				// AcceptAllChangesOnSuccess = false yaparak OUTPUT clause kullanımını engelle
				var result = base.SaveChanges(false);
				if (acceptAllChangesOnSuccess)
				{
					ChangeTracker.AcceptAllChanges();
				}
				return result;
			}
		}

		// Trigger'ları handle etmek için SaveChangesAsync metodunu override et
		public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
		{
			try
			{
				// OUTPUT clause kullanımını engellemek için acceptAllChangesOnSuccess = false kullan
				// Bu, Entity Framework Core'un OUTPUT clause kullanmasını engeller
				var result = await base.SaveChangesAsync(false, cancellationToken);
				if (acceptAllChangesOnSuccess)
				{
					ChangeTracker.AcceptAllChanges();
				}
				return result;
			}
			catch (DbUpdateException ex) when (ex.InnerException is SqlException sqlEx && 
				(sqlEx.Message.Contains("trigger", StringComparison.OrdinalIgnoreCase) || 
				 sqlEx.Message.Contains("OUTPUT clause", StringComparison.OrdinalIgnoreCase) ||
				 sqlEx.Message.Contains("database triggers", StringComparison.OrdinalIgnoreCase)))
			{
				// Trigger hatası durumunda, OUTPUT clause kullanmadan tekrar dene
				// AcceptAllChangesOnSuccess = false yaparak OUTPUT clause kullanımını engelle
				var result = await base.SaveChangesAsync(false, cancellationToken);
				if (acceptAllChangesOnSuccess)
				{
					ChangeTracker.AcceptAllChanges();
				}
				return result;
			}
		}
	}
}


