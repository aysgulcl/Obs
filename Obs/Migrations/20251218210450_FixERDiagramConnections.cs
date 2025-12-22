using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Obs.Migrations
{
    /// <inheritdoc />
    public partial class FixERDiagramConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OgrenciDersKayitlari_DersProgramlari_DersProgramiId",
                table: "OgrenciDersKayitlari");

            // AktifDonemler tablosundaki duplicate kayıtları temizle
            // Aynı (AkademikYil, Donem) kombinasyonuna sahip kayıtlardan en son olanı tut, diğerlerini sil
            migrationBuilder.Sql(@"
                WITH DuplicateCTE AS (
                    SELECT Id,
                           ROW_NUMBER() OVER (PARTITION BY AkademikYil, Donem ORDER BY OlusturmaTarihi DESC, Id DESC) AS RowNum
                    FROM AktifDonemler
                )
                DELETE FROM AktifDonemler
                WHERE Id IN (
                    SELECT Id FROM DuplicateCTE WHERE RowNum > 1
                );
            ");

            // DersKayitZamanlari tablosundaki duplicate kayıtları temizle
            migrationBuilder.Sql(@"
                WITH DuplicateCTE AS (
                    SELECT Id,
                           ROW_NUMBER() OVER (PARTITION BY AkademikYil, Donem ORDER BY OlusturmaTarihi DESC, Id DESC) AS RowNum
                    FROM DersKayitZamanlari
                )
                DELETE FROM DersKayitZamanlari
                WHERE Id IN (
                    SELECT Id FROM DuplicateCTE WHERE RowNum > 1
                );
            ");

            // OgrenciDonemAGNOLari'deki tüm (AkademikYil, Donem) kombinasyonları için eksik AktifDonem kayıtlarını oluştur
            migrationBuilder.Sql(@"
                INSERT INTO AktifDonemler (AkademikYil, Donem, Aktif, Durum, OlusturmaTarihi)
                SELECT DISTINCT 
                    odk.AkademikYil,
                    odk.Donem,
                    0 AS Aktif,
                    'Closed' AS Durum,
                    GETDATE() AS OlusturmaTarihi
                FROM OgrenciDonemAGNOLari odk
                WHERE NOT EXISTS (
                    SELECT 1 
                    FROM AktifDonemler ad 
                    WHERE ad.AkademikYil = odk.AkademikYil 
                      AND ad.Donem = odk.Donem
                );
            ");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_DersKayitZamanlari_AkademikYil_Donem",
                table: "DersKayitZamanlari",
                columns: new[] { "AkademikYil", "Donem" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_AktifDonemler_AkademikYil_Donem",
                table: "AktifDonemler",
                columns: new[] { "AkademikYil", "Donem" });

            migrationBuilder.CreateIndex(
                name: "IX_OgrenciDonemAGNOLari_AkademikYil_Donem",
                table: "OgrenciDonemAGNOLari",
                columns: new[] { "AkademikYil", "Donem" });

            migrationBuilder.CreateIndex(
                name: "IX_OgrenciDersKayitlari_AkademikYil_Donem",
                table: "OgrenciDersKayitlari",
                columns: new[] { "AkademikYil", "Donem" });

            migrationBuilder.CreateIndex(
                name: "IX_DersKayitZamanlari_AkademikYil_Donem",
                table: "DersKayitZamanlari",
                columns: new[] { "AkademikYil", "Donem" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AktifDonemler_AkademikYil_Donem",
                table: "AktifDonemler",
                columns: new[] { "AkademikYil", "Donem" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_OgrenciDersKayitlari_DersKayitZamanlari_AkademikYil_Donem",
                table: "OgrenciDersKayitlari",
                columns: new[] { "AkademikYil", "Donem" },
                principalTable: "DersKayitZamanlari",
                principalColumns: new[] { "AkademikYil", "Donem" });

            migrationBuilder.AddForeignKey(
                name: "FK_OgrenciDersKayitlari_DersProgramlari_DersProgramiId",
                table: "OgrenciDersKayitlari",
                column: "DersProgramiId",
                principalTable: "DersProgramlari",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OgrenciDonemAGNOLari_AktifDonemler_AkademikYil_Donem",
                table: "OgrenciDonemAGNOLari",
                columns: new[] { "AkademikYil", "Donem" },
                principalTable: "AktifDonemler",
                principalColumns: new[] { "AkademikYil", "Donem" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OgrenciDersKayitlari_DersKayitZamanlari_AkademikYil_Donem",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropForeignKey(
                name: "FK_OgrenciDersKayitlari_DersProgramlari_DersProgramiId",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropForeignKey(
                name: "FK_OgrenciDonemAGNOLari_AktifDonemler_AkademikYil_Donem",
                table: "OgrenciDonemAGNOLari");

            migrationBuilder.DropIndex(
                name: "IX_OgrenciDonemAGNOLari_AkademikYil_Donem",
                table: "OgrenciDonemAGNOLari");

            migrationBuilder.DropIndex(
                name: "IX_OgrenciDersKayitlari_AkademikYil_Donem",
                table: "OgrenciDersKayitlari");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_DersKayitZamanlari_AkademikYil_Donem",
                table: "DersKayitZamanlari");

            migrationBuilder.DropIndex(
                name: "IX_DersKayitZamanlari_AkademikYil_Donem",
                table: "DersKayitZamanlari");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_AktifDonemler_AkademikYil_Donem",
                table: "AktifDonemler");

            migrationBuilder.DropIndex(
                name: "IX_AktifDonemler_AkademikYil_Donem",
                table: "AktifDonemler");

            migrationBuilder.AddForeignKey(
                name: "FK_OgrenciDersKayitlari_DersProgramlari_DersProgramiId",
                table: "OgrenciDersKayitlari",
                column: "DersProgramiId",
                principalTable: "DersProgramlari",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
