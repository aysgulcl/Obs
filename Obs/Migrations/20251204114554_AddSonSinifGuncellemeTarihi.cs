using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddSonSinifGuncellemeTarihi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "SonSinifGuncellemeTarihi",
                table: "SistemTarihleri",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SonSinifGuncellemeTarihi",
                table: "SistemTarihleri");
        }
    }
}
