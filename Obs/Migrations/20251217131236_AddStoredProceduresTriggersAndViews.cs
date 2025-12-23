using Microsoft.EntityFrameworkCore.Migrations;
using System.Reflection;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddStoredProceduresTriggersAndViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var assembly = typeof(AddStoredProceduresTriggersAndViews).Assembly;
            
            // SQL dosyalarını embedded resource'dan oku ve çalıştır
            var sqlFiles = new[]
            {
                "Obs.Scripts.SP_GetOgrenciTranskript.sql",
                "Obs.Scripts.SP_GetDersKayitIstatistikleri.sql",
                "Obs.Scripts.SP_HesaplaOgrenciAGNO.sql",
                "Obs.Scripts.SP_GetAktifDonemOgrencileri.sql",
                "Obs.Scripts.SP_GetDersOgrenciListesi.sql",
                "Obs.Scripts.TRG_UpdateOgrenciOrtalama.sql",
                "Obs.Scripts.TRG_UpdateOgrenciDonemAGNO.sql",
                "Obs.Scripts.TRG_UpdateAkademikDurum.sql",
                "Obs.Scripts.TRG_UpdateDersKayitIstatistikleri.sql",
                "Obs.Scripts.TRG_PreventRequiredCourseModification.sql",
                "Obs.Scripts.VW_OgrenciDersDetaylari.sql"
            };
            
            foreach (var resourceName in sqlFiles)
            {
                var possibleNames = new[]
                {
                    resourceName,
                    resourceName.Replace("Obs.Scripts.", "Scripts."),
                    resourceName.Replace("Obs.Scripts.", "")
                };
                
                Stream? resourceStream = null;
                
                foreach (var name in possibleNames)
                {
                    resourceStream = assembly.GetManifestResourceStream(name);
                    if (resourceStream != null)
                        break;
                }
                
                if (resourceStream == null)
                {
                    var available = string.Join(", ", assembly.GetManifestResourceNames());
                    throw new InvalidOperationException(
                        $"Embedded resource '{resourceName}' not found. Available: {available}");
                }
                
                using (resourceStream)
                using (var reader = new System.IO.StreamReader(resourceStream))
                {
                    var sqlScript = reader.ReadToEnd();
                    migrationBuilder.Sql(sqlScript);
                }
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Stored Procedures
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS SP_GetOgrenciTranskript;");
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS SP_GetDersKayitIstatistikleri;");
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS SP_HesaplaOgrenciAGNO;");
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS SP_GetAktifDonemOgrencileri;");
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS SP_GetDersOgrenciListesi;");
            
            // Triggers (Table-level)
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_UpdateOgrenciOrtalama;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_UpdateOgrenciDonemAGNO;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_UpdateAkademikDurum;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_UpdateDersKayitIstatistikleri;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_PreventRequiredCourseModification;");
            
            // View
            migrationBuilder.Sql("DROP VIEW IF EXISTS VW_OgrenciDersDetaylari;");
            
            // Audit tabloları (eğer oluşturulduysa)
            migrationBuilder.Sql("DROP TABLE IF EXISTS OgrenciDersKayitlariAudit;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS DatabaseAuditLog;");
        }
    }
}
