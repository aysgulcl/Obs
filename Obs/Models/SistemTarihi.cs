using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Obs.Models
{
	public class SistemTarihi
	{
		[Key]
		public int Id { get; set; }

		[Required]
		[Display(Name = "Sistem Tarihi")]
		public DateTime Tarih { get; set; }

		[Display(Name = "Açıklama")]
		public string? Aciklama { get; set; }

	[Display(Name = "Güncelleme Tarihi")]
	public DateTime GuncellemeTarihi { get; set; } = DateTime.UtcNow;

	[Display(Name = "Son Sınıf Güncelleme Tarihi")]
	public DateTime? SonSinifGuncellemeTarihi { get; set; }
}
}

