using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Obs.Models
{
	public class OgrenciDonemAGNO
	{
		public int Id { get; set; }

		[Required]
		public string StudentId { get; set; } = string.Empty;

		// Navigation property
		[ForeignKey("StudentId")]
		public virtual ApplicationUser? Student { get; set; }

		[Required]
		public int AkademikYil { get; set; } // 2025 gibi

		[Required]
		[Range(1, 2)]
		public int Donem { get; set; } // 1 = Güz, 2 = Bahar
		
		// Navigation properties for period references (optional, for ER diagram clarity)
		// These will be configured via Fluent API to use composite foreign key (AkademikYil + Donem)

		[Required]
		[Precision(4, 2)]
		public decimal AGNO { get; set; } // Dönem AGNO'su

		public DateTime HesaplamaTarihi { get; set; } = DateTime.UtcNow;

		public DateTime? GuncellemeTarihi { get; set; }
	}
}

