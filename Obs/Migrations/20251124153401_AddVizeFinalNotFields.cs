using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddVizeFinalNotFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FinalNot",
                table: "OgrenciDersKayitlari",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VizeNot",
                table: "OgrenciDersKayitlari",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FinalNot",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropColumn(
                name: "VizeNot",
                table: "OgrenciDersKayitlari");
        }
    }
}
