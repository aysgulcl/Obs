using Microsoft.EntityFrameworkCore.Migrations;
using System.Reflection;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class PreventRequiredCourseModificationOutsideRegistrationPeriod : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Zorunlu derslerin kayıt zamanı dışında değiştirilmesini engelleyen trigger
            // SQL script dosyasından oku: Scripts/TRG_PreventRequiredCourseModification.sql
            // Migration sınıfının assembly'sini kullan (daha güvenli)
            var assembly = typeof(PreventRequiredCourseModificationOutsideRegistrationPeriod).Assembly;
            
            // Olası resource adlarını dene (farklı .NET sürümleri farklı formatlar kullanabilir)
            var possibleResourceNames = new[]
            {
                "Obs.Scripts.TRG_PreventRequiredCourseModification.sql",
                "Scripts.TRG_PreventRequiredCourseModification.sql",
                "TRG_PreventRequiredCourseModification.sql"
            };
            
            Stream? resourceStream = null;
            
            // İlk bulunan resource'u kullan
            foreach (var resourceName in possibleResourceNames)
            {
                resourceStream = assembly.GetManifestResourceStream(resourceName);
                if (resourceStream != null)
                {
                    break;
                }
            }
            
            // Eğer hiçbir resource bulunamadıysa, mevcut resource'ları listele (debug için)
            if (resourceStream == null)
            {
                var availableResources = assembly.GetManifestResourceNames();
                var availableResourcesList = string.Join(", ", availableResources);
                throw new InvalidOperationException(
                    $"Embedded resource not found. Tried: {string.Join(", ", possibleResourceNames)}. " +
                    $"Available resources: {availableResourcesList}");
            }
            
            using (resourceStream)
            using (var reader = new System.IO.StreamReader(resourceStream))
            {
                var sqlScript = reader.ReadToEnd();
                migrationBuilder.Sql(sqlScript);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_PreventRequiredCourseModification;");
        }
    }
}
