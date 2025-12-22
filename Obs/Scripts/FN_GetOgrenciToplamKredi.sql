-- Öğrencinin toplam aldığı krediyi hesaplayan scalar-valued function
-- Parametre: @StudentId (nvarchar) - Öğrenci ID
-- Dönen: INT - Öğrencinin toplam aldığı kredi sayısı

CREATE FUNCTION FN_GetOgrenciToplamKredi
(
    @StudentId NVARCHAR(450)
)
RETURNS INT
AS
BEGIN
    DECLARE @ToplamKredi INT = 0;
    
    SELECT @ToplamKredi = ISNULL(SUM(Kredi), 0)
    FROM OgrenciDersKayitlari
    WHERE StudentId = @StudentId
        AND HarfNotu IS NOT NULL
        AND HarfNotu != ''
        AND HarfNotu != '-'
        AND HarfNotu != 'M'
        AND HarfNotu != 'G';
    
    RETURN @ToplamKredi;
END;
