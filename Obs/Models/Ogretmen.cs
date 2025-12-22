using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Obs.Models
{
	public class Ogretmen
	{
		[Key]
		public int Id { get; set; }

		[Required]
		[StringLength(450)]
		[Display(Name = "Kullanıcı ID")]
		public string UserId { get; set; } = string.Empty;

		[StringLength(50)]
		[Display(Name = "Öğretmen No")]
		public string? OgretmenNo { get; set; }

		[Display(Name = "Oluşturma Tarihi")]
		public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow;

		[Display(Name = "Güncelleme Tarihi")]
		public DateTime? GuncellemeTarihi { get; set; }

		// Navigation property
		[ForeignKey("UserId")]
		public virtual ApplicationUser? User { get; set; }
	}
}
