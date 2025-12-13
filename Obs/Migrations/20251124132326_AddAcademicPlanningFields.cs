using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddAcademicPlanningFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Donem",
                table: "DersProgramlari",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsSecmeli",
                table: "DersProgramlari",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Kontenjan",
                table: "DersProgramlari",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "OgrenciDersKayitlari",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StudentId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DersProgramiId = table.Column<int>(type: "int", nullable: false),
                    AkademikYil = table.Column<int>(type: "int", nullable: false),
                    Donem = table.Column<int>(type: "int", nullable: false),
                    IsSecmeli = table.Column<bool>(type: "bit", nullable: false),
                    IsUstten = table.Column<bool>(type: "bit", nullable: false),
                    IsAlttan = table.Column<bool>(type: "bit", nullable: false),
                    HamNot = table.Column<int>(type: "int", nullable: true),
                    HarfNotu = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Kredi = table.Column<int>(type: "int", nullable: false),
                    Durum = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    KayitTarihi = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OgrenciDersKayitlari", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OgrenciDersKayitlari");

            migrationBuilder.DropColumn(
                name: "Donem",
                table: "DersProgramlari");

            migrationBuilder.DropColumn(
                name: "IsSecmeli",
                table: "DersProgramlari");

            migrationBuilder.DropColumn(
                name: "Kontenjan",
                table: "DersProgramlari");
        }
    }
}
