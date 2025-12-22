using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class AddMissingForeignKeysToKullanicilar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "StudentId",
                table: "OgrenciDersKayitlari",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AlterColumn<string>(
                name: "OgretmenId",
                table: "DersProgramlari",
                type: "nvarchar(450)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.CreateIndex(
                name: "IX_OgrenciDersKayitlari_StudentId",
                table: "OgrenciDersKayitlari",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_DersProgramlari_OgretmenId",
                table: "DersProgramlari",
                column: "OgretmenId");

            migrationBuilder.AddForeignKey(
                name: "FK_DersProgramlari_Kullanicilar_OgretmenId",
                table: "DersProgramlari",
                column: "OgretmenId",
                principalTable: "Kullanicilar",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OgrenciDersKayitlari_Kullanicilar_StudentId",
                table: "OgrenciDersKayitlari",
                column: "StudentId",
                principalTable: "Kullanicilar",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OgrenciDonemAGNOLari_Kullanicilar_StudentId",
                table: "OgrenciDonemAGNOLari",
                column: "StudentId",
                principalTable: "Kullanicilar",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DersProgramlari_Kullanicilar_OgretmenId",
                table: "DersProgramlari");

            migrationBuilder.DropForeignKey(
                name: "FK_OgrenciDersKayitlari_Kullanicilar_StudentId",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropForeignKey(
                name: "FK_OgrenciDonemAGNOLari_Kullanicilar_StudentId",
                table: "OgrenciDonemAGNOLari");

            migrationBuilder.DropIndex(
                name: "IX_OgrenciDersKayitlari_StudentId",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropIndex(
                name: "IX_DersProgramlari_OgretmenId",
                table: "DersProgramlari");

            migrationBuilder.AlterColumn<string>(
                name: "StudentId",
                table: "OgrenciDersKayitlari",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AlterColumn<string>(
                name: "OgretmenId",
                table: "DersProgramlari",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");
        }
    }
}
