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
            // Audit tetikleyicisi kullanıcı isteğiyle kaldırıldı.
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_DatabaseAudit ON DATABASE;");
            migrationBuilder.Sql("DROP TABLE IF EXISTS DatabaseAuditLog;");
        }
    }
}
