using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace Obs.Models
{
	public class OgrenciDersKaydi
	{
		public int Id { get; set; }

		[Required]
		public string StudentId { get; set; } = string.Empty;

		[Required]
		public int DersProgramiId { get; set; }

		// Navigation properties
		[ForeignKey("StudentId")]
		public virtual ApplicationUser? Student { get; set; }

		[ForeignKey("DersProgramiId")]
		public virtual DersProgrami? DersProgrami { get; set; }

		[Required]
		public int AkademikYil { get; set; } // 2025 gibi

		[Required]
		[Range(1, 2)]
		public int Donem { get; set; }
		
		// Navigation properties for period references (optional, for ER diagram clarity)
		// These will be configured via Fluent API to use composite foreign key (AkademikYil + Donem)

		public bool IsSecmeli { get; set; }
		public bool IsUstten { get; set; }
		public bool IsAlttan { get; set; }

		[Range(0, 100)]
		public int? VizeNot { get; set; }

		[Range(0, 100)]
		public int? FinalNot { get; set; }

		[Range(0, 100)]
		public int? ButNot { get; set; } // Bütünleme sınavı notu (FF alan öğrenciler için)

		[Range(0, 100)]
		public int? HamNot { get; set; } // Hesaplanan: Vize %40 + Final %60 (ButNot varsa FinalNot yerine ButNot kullanılır)

		public string? HarfNotu { get; set; }

		[Range(0, 10)]
		public int Kredi { get; set; }

		public string Durum { get; set; } = "Devam"; // Devam, Gecti, Kaldi

		public DateTime KayitTarihi { get; set; } = DateTime.UtcNow;
	}
}

