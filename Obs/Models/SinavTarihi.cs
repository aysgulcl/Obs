using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Obs.Models
{
	public class SinavTarihi
	{
		[Key]
		public int Id { get; set; }

		[Required]
		[Display(Name = "Ders Programı")]
		public int DersProgramiId { get; set; }

		[ForeignKey("DersProgramiId")]
		public DersProgrami DersProgrami { get; set; }

		[Required]
		[Display(Name = "Sınav Tipi")]
		[StringLength(20)]
		public string SinavTipi { get; set; } // "Vize", "Final" veya "Büt" (Bütünleme)

		[Required]
		[Display(Name = "Sınav Tarihi")]
		public DateTime Tarih { get; set; }

		[Display(Name = "Saat")]
		[StringLength(10)]
		public string? Saat { get; set; }

		[Display(Name = "Salon")]
		[StringLength(50)]
		public string? Salon { get; set; }

		[Display(Name = "Açıklama")]
		public string? Aciklama { get; set; }

		[Display(Name = "Oluşturma Tarihi")]
		public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow;
	}

}

