using System;
using System.ComponentModel.DataAnnotations;

namespace Obs.Models
{
	public class AktifDonem
	{
		public int Id { get; set; }

		[Required]
		[Display(Name = "Akademik Yıl")]
		public int AkademikYil { get; set; }

		[Required]
		[Range(1, 2, ErrorMessage = "Dönem 1 (Güz) veya 2 (Bahar) olmalıdır.")]
		[Display(Name = "Dönem")]
		public int Donem { get; set; } // 1=Güz, 2=Bahar

		[Display(Name = "Aktif")]
		public bool Aktif { get; set; } = true;

		[Display(Name = "Durum")]
		public string Durum { get; set; } = "Open"; // Open veya Closed

		[Display(Name = "Oluşturma Tarihi")]
		public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow;

		[Display(Name = "Güncelleme Tarihi")]
		public DateTime? GuncellemeTarihi { get; set; }

		[Display(Name = "Kapanma Tarihi")]
		public DateTime? KapanmaTarihi { get; set; }

		[Display(Name = "Açıklama")]
		public string? Aciklama { get; set; }
	}
}

