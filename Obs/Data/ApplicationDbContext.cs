using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Obs.Models;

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
			builder.Entity<IdentityUserToken<string>>().ToTable("KullaniciJetonlari");

			// DersProgrami tablo adı
			builder.Entity<DersProgrami>().ToTable("DersProgramlari");
			builder.Entity<OgrenciDersKaydi>().ToTable("OgrenciDersKayitlari");
			builder.Entity<DersKayitZamani>().ToTable("DersKayitZamanlari");
			builder.Entity<AktifDonem>().ToTable("AktifDonemler");
		}
	}
}


