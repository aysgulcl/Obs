using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace Obs.Models
{
	public class OgrenciDonemAGNO
	{
		public int Id { get; set; }

		[Required]
		public string StudentId { get; set; } = string.Empty;

		[Required]
		public int AkademikYil { get; set; } // 2025 gibi

		[Required]
		[Range(1, 2)]
		public int Donem { get; set; } // 1 = Güz, 2 = Bahar

		[Required]
		[Precision(4, 2)]
		public decimal AGNO { get; set; } // Dönem AGNO'su

		public DateTime HesaplamaTarihi { get; set; } = DateTime.UtcNow;

		public DateTime? GuncellemeTarihi { get; set; }
	}
}

