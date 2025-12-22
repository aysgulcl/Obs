using Microsoft.EntityFrameworkCore.Migrations;
using System.Reflection;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddFunctions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var assembly = typeof(AddFunctions).Assembly;
            
            // SQL dosyalarını embedded resource'dan oku ve çalıştır
            var sqlFiles = new[]
            {
                "Obs.Scripts.FN_GetHarfNotuKatsayisi.sql",
                "Obs.Scripts.FN_GetOgrenciToplamKredi.sql",
                "Obs.Scripts.FN_GetDersOgrenciListesi.sql"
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
            // Functions
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS FN_GetHarfNotuKatsayisi;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS FN_GetOgrenciToplamKredi;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS FN_GetDersOgrenciListesi;");
        }
    }
}
