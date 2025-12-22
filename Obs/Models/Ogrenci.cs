using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Obs.Models
{
	public class Ogrenci
	{
		[Key]
		public int Id { get; set; }

		[Required]
		[StringLength(450)]
		[Display(Name = "Kullanıcı ID")]
		public string UserId { get; set; } = string.Empty;

		[Required]
		[StringLength(50)]
		[Display(Name = "Öğrenci No")]
		public string OgrenciNo { get; set; } = string.Empty;

		[Required]
		[Display(Name = "Kayıt Yılı")]
		public int KayitYili { get; set; }

		[Display(Name = "Oluşturma Tarihi")]
		public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow;

		[Display(Name = "Güncelleme Tarihi")]
		public DateTime? GuncellemeTarihi { get; set; }

		// Navigation property
		[ForeignKey("UserId")]
		public virtual ApplicationUser? User { get; set; }
	}
}
