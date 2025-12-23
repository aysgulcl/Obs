using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Obs.Models
{
    public class ApplicationUser : IdentityUser
    {
        public bool IsApproved { get; set; } = false;
        public string? RequestedRole { get; set; } // "Ogrenci" veya "Ogretmen"
        
        [Display(Name = "Bölüm")]
        public string? Bolum { get; set; } // Bilgisayar Mühendisliği, vb.
        
        [Display(Name = "Sınıf")]
        public string? Sinif { get; set; } // 1. Sınıf, 2. Sınıf, 3. Sınıf, 4. Sınıf, Mezun
        
        [Display(Name = "Ortalama")]
        [Precision(4, 2)]
        public decimal? Ortalama { get; set; }
        
        [Display(Name = "Mezun")]
        public bool Mezun { get; set; } = false;
        
        [Display(Name = "Mezuniyet Tarihi")]
        public DateTime? MezuniyetTarihi { get; set; }
        
        [Display(Name = "Dönem Tekrarı Gerekiyor")]
        public bool DönemTekrarıGerekiyor { get; set; } = false;
        
        [Display(Name = "Ad")]
        public string? Ad { get; set; }
        
        [Display(Name = "Soyad")]
        public string? Soyad { get; set; }

        [Display(Name = "Akademik Durum")]
        public string AkademikDurum { get; set; } = "Normal"; // Normal, SinifTekrari, Capraz
    }
}

