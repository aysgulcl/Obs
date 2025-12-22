using Microsoft.EntityFrameworkCore.Migrations;
using System.Reflection;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddDatabaseLevelTrigger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Database-level trigger ekle (Database Triggers klasöründe görünür)
            var assembly = typeof(AddDatabaseLevelTrigger).Assembly;
            var resourceName = "Obs.Scripts.TRG_DatabaseAudit.sql";
            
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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_DatabaseAudit ON DATABASE;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS DatabaseAuditLog;");
        }
    }
}
