using System.ComponentModel.DataAnnotations;

namespace Obs.Models
{
	public class SinifDonem
	{
		[Key]
		public int Id { get; set; }

		[Required]
		[StringLength(20)]
		[Display(Name = "Sınıf")]
		public string Sinif { get; set; } = string.Empty; // "1. Sınıf", "2. Sınıf", "3. Sınıf", "4. Sınıf"

		[Required]
		[Display(Name = "Akademik Yıl")]
		public int AkademikYil { get; set; }

		[Required]
		[Range(1, 2, ErrorMessage = "Dönem 1 (Güz) veya 2 (Bahar) olmalıdır.")]
		[Display(Name = "Dönem")]
		public int Donem { get; set; } // 1=Güz, 2=Bahar

		[Display(Name = "Aktif")]
		public bool Aktif { get; set; } = true;

		[Display(Name = "Oluşturma Tarihi")]
		public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow;

		[Display(Name = "Güncelleme Tarihi")]
		public DateTime? GuncellemeTarihi { get; set; }
	}
}
