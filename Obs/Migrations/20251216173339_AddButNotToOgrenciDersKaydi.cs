using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddButNotToOgrenciDersKaydi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ButNot",
                table: "OgrenciDersKayitlari",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OgrenciDersKayitlari_DersProgramiId",
                table: "OgrenciDersKayitlari",
                column: "DersProgramiId");

            migrationBuilder.AddForeignKey(
                name: "FK_OgrenciDersKayitlari_DersProgramlari_DersProgramiId",
                table: "OgrenciDersKayitlari",
                column: "DersProgramiId",
                principalTable: "DersProgramlari",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OgrenciDersKayitlari_DersProgramlari_DersProgramiId",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropIndex(
                name: "IX_OgrenciDersKayitlari_DersProgramiId",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropColumn(
                name: "ButNot",
                table: "OgrenciDersKayitlari");
        }
    }
}
