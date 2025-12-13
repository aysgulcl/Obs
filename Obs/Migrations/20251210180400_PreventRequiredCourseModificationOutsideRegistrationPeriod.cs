using Microsoft.EntityFrameworkCore.Migrations;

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
            migrationBuilder.Sql(@"
                CREATE TRIGGER TRG_PreventRequiredCourseModification
                ON OgrenciDersKayitlari
                AFTER INSERT, UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    
                    -- Sistem tarihini al (SistemTarihleri tablosundan en son kayıt)
                    DECLARE @SistemTarihi DATETIME;
                    SELECT TOP 1 @SistemTarihi = Tarih 
                    FROM SistemTarihleri 
                    ORDER BY GuncellemeTarihi DESC;
                    
                    -- Eğer sistem tarihi yoksa gerçek tarihi kullan
                    IF @SistemTarihi IS NULL
                        SET @SistemTarihi = GETDATE();
                    
                    -- INSERT işlemi için kontrol (kayıt zamanı dışında yeni zorunlu ders eklenmesini engelle)
                    IF EXISTS (SELECT * FROM inserted) AND NOT EXISTS (SELECT * FROM deleted)
                    BEGIN
                        -- Yeni eklenen kayıtlar için kontrol
                        IF EXISTS (
                            SELECT 1 
                            FROM inserted i
                            INNER JOIN DersProgramlari dp ON i.DersProgramiId = dp.Id
                            LEFT JOIN DersKayitZamanlari dkz ON i.AkademikYil = dkz.AkademikYil 
                                AND i.Donem = dkz.Donem 
                                AND dkz.Aktif = 1
                            WHERE dp.IsSecmeli = 0  -- Zorunlu ders
                                AND (
                                    dkz.Id IS NULL  -- Kayıt zamanı tanımlı değil
                                    OR CAST(@SistemTarihi AS DATE) NOT BETWEEN CAST(dkz.BaslangicTarihi AS DATE) 
                                        AND CAST(dkz.BitisTarihi AS DATE)  -- Kayıt zamanı dışında
                                )
                        )
                        BEGIN
                            RAISERROR('Zorunlu dersler sadece kayıt zamanında eklenebilir.', 16, 1);
                            ROLLBACK TRANSACTION;
                            RETURN;
                        END
                    END
                    
                    -- UPDATE işlemi için kontrol
                    IF EXISTS (SELECT * FROM inserted) AND EXISTS (SELECT * FROM deleted)
                    BEGIN
                        -- Güncellenen kayıtlar için kontrol
                        IF EXISTS (
                            SELECT 1 
                            FROM inserted i
                            INNER JOIN DersProgramlari dp ON i.DersProgramiId = dp.Id
                            INNER JOIN DersKayitZamanlari dkz ON i.AkademikYil = dkz.AkademikYil 
                                AND i.Donem = dkz.Donem 
                                AND dkz.Aktif = 1
                            WHERE dp.IsSecmeli = 0  -- Zorunlu ders
                                AND CAST(@SistemTarihi AS DATE) NOT BETWEEN CAST(dkz.BaslangicTarihi AS DATE) 
                                    AND CAST(dkz.BitisTarihi AS DATE)  -- Kayıt zamanı dışında
                                AND CAST(i.KayitTarihi AS DATE) BETWEEN CAST(dkz.BaslangicTarihi AS DATE) 
                                    AND CAST(dkz.BitisTarihi AS DATE)  -- Kayıt zamanında seçilmiş
                        )
                        BEGIN
                            RAISERROR('Zorunlu dersler kayıt zamanı dışında değiştirilemez.', 16, 1);
                            ROLLBACK TRANSACTION;
                            RETURN;
                        END
                    END
                    
                    -- DELETE işlemi için kontrol
                    IF EXISTS (SELECT * FROM deleted) AND NOT EXISTS (SELECT * FROM inserted)
                    BEGIN
                        -- Silinen kayıtlar için kontrol
                        IF EXISTS (
                            SELECT 1 
                            FROM deleted d
                            INNER JOIN DersProgramlari dp ON d.DersProgramiId = dp.Id
                            INNER JOIN DersKayitZamanlari dkz ON d.AkademikYil = dkz.AkademikYil 
                                AND d.Donem = dkz.Donem 
                                AND dkz.Aktif = 1
                            WHERE dp.IsSecmeli = 0  -- Zorunlu ders
                                AND CAST(@SistemTarihi AS DATE) NOT BETWEEN CAST(dkz.BaslangicTarihi AS DATE) 
                                    AND CAST(dkz.BitisTarihi AS DATE)  -- Kayıt zamanı dışında
                                AND CAST(d.KayitTarihi AS DATE) BETWEEN CAST(dkz.BaslangicTarihi AS DATE) 
                                    AND CAST(dkz.BitisTarihi AS DATE)  -- Kayıt zamanında seçilmiş
                        )
                        BEGIN
                            RAISERROR('Zorunlu dersler kayıt zamanı dışında silinemez.', 16, 1);
                            ROLLBACK TRANSACTION;
                            RETURN;
                        END
                    END
                END;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TRG_PreventRequiredCourseModification;");
        }
    }
}
