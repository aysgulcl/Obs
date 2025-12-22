using System.Collections.Generic;

namespace Obs.Models
{
	public class OgrenciNotItem
	{
		public int KayitId { get; set; }
		public string StudentId { get; set; } = string.Empty;
		public string StudentEmail { get; set; } = string.Empty;
		public string? StudentAdSoyad { get; set; }
		public int? VizeNot { get; set; }
		public int? FinalNot { get; set; }
		public int? ButNot { get; set; } // Bütünleme sınavı notu (FF alan öğrenciler için)
		public int? HamNot { get; set; } // Hesaplanan: Vize %40 + Final %60 (ButNot varsa FinalNot yerine ButNot kullanılır)
		public string? HarfNotu { get; set; }
	}

	public class OgrenciNotInput
	{
		public int KayitId { get; set; }
		public int? VizeNot { get; set; }
		public int? FinalNot { get; set; }
		public int? ButNot { get; set; } // Bütünleme sınavı notu (FF alan öğrenciler için)
		public string? HarfNotu { get; set; } // Manuel harf notu girişi için (< 10 öğrenci durumunda)
	}

	public class OgretmenDersNotViewModel
	{
		public DersProgrami Ders { get; set; } = new DersProgrami();
		public List<OgrenciNotItem> Kayitlar { get; set; } = new List<OgrenciNotItem>();
		public int ToplamOgrenci => Kayitlar.Count;
	}
}

