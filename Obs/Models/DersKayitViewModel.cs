using System.Collections.Generic;

namespace Obs.Models
{
	public class DersKayitViewModel
	{
		public int AkademikYil { get; set; }
		public int Donem { get; set; }
		public string Sinif { get; set; } = string.Empty;
		public string Bolum { get; set; } = string.Empty;

		public List<DersProgrami> ZorunluDersler { get; set; } = new();
		public List<DersProgrami> SecmeliDersler { get; set; } = new();
		public List<int> SeciliDersIds { get; set; } = new();

		public int ToplamGerekenKredi { get; set; } = 30;
		public int MaxKredi { get; set; } = 45;
		public int SecmeliZorunluAdet { get; set; }
		public int MevcutToplamKredi { get; set; }

		public string? TempMessage { get; set; }
	}
}

