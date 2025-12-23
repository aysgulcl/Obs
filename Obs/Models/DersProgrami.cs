using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace Obs.Models
{
    public class DersProgrami
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Bölüm seçimi gereklidir")]
        [Display(Name = "Bölüm")]
        public string Bolum { get; set; } // Bilgisayar Mühendisliği

        [Required(ErrorMessage = "Sınıf seçimi gereklidir")]
        [Display(Name = "Sınıf")]
        public string Sinif { get; set; } // 1. Sınıf, 2. Sınıf...

        [Required(ErrorMessage = "Öğretmen seçimi gereklidir")]
        [Display(Name = "Öğretmen")]
        public string OgretmenId { get; set; }

        // Navigation property
        [ForeignKey("OgretmenId")]
        public virtual ApplicationUser? Ogretmen { get; set; }

        [Required(ErrorMessage = "Ders seçimi gereklidir")]
        [Display(Name = "Ders")]
        public string DersAdi { get; set; }

        [Required(ErrorMessage = "Gün seçimi gereklidir")]
        [Display(Name = "Gün")]
        public string Gun { get; set; } // Pazartesi, Salı, Çarşamba, Perşembe, Cuma

        [Required(ErrorMessage = "Saat seçimi gereklidir")]
        [Display(Name = "Saat")]
        public string Saat { get; set; } // 08:00, 09:00, 10:00, vb.

		[Range(1, 10, ErrorMessage = "Kredi 1-10 arasında olmalıdır.")]
		public int Kredi { get; set; } = 3;

        [Required]
        [Range(1, 2, ErrorMessage = "Dönem 1 veya 2 olmalıdır.")]
        public int Donem { get; set; } // 1=Güz, 2=Bahar

        public bool IsSecmeli { get; set; }

        [Range(1, 200, ErrorMessage = "Kontenjan 1-200 arasında olmalıdır.")]
        public int Kontenjan { get; set; } = 30;

        // Seçmeli ders gruplama için: Aynı seçmeli ders grubundaki iki ders aynı SecmeliGrupId'ye sahip olur
        // Örnek: "Zeki Sistemlere Giriş" ve "Kablosuz Ağlar" aynı SecmeliGrupId'ye sahip olabilir
        public int? SecmeliGrupId { get; set; }

        // Trigger ile otomatik güncellenecek alan
        public int KayitliOgrenciSayisi { get; set; } = 0;
    }
}

