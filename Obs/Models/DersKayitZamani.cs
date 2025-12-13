using System;
using System.ComponentModel.DataAnnotations;

namespace Obs.Models
{
	public class DersKayitZamani
	{
		public int Id { get; set; }

		[Required]
		public int AkademikYil { get; set; }

		[Required]
		[Range(1, 2)]
		public int Donem { get; set; } // 1=Güz, 2=Bahar

		[Required]
		public DateTime BaslangicTarihi { get; set; }

		[Required]
		public DateTime BitisTarihi { get; set; }

		public bool Aktif { get; set; } = false;

		public DateTime OlusturmaTarihi { get; set; } = DateTime.UtcNow;
	}
}

