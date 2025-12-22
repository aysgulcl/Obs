-- Veritabanı seviyesinde DDL (Data Definition Language) değişikliklerini loglayan trigger
-- Database-level trigger - Database Triggers klasöründe görünür
-- Tablo, view, procedure gibi objelerin oluşturulması/silinmesi/güncellenmesini loglar

CREATE TRIGGER TRG_DatabaseAudit
ON DATABASE
FOR CREATE_TABLE, DROP_TABLE, ALTER_TABLE,
    CREATE_VIEW, DROP_VIEW, ALTER_VIEW,
    CREATE_PROCEDURE, DROP_PROCEDURE, ALTER_PROCEDURE,
    CREATE_TRIGGER, DROP_TRIGGER, ALTER_TRIGGER
AS
BEGIN
    SET NOCOUNT ON;
    
    -- Audit tablosu yoksa oluştur
    IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'DatabaseAuditLog')
    BEGIN
        CREATE TABLE DatabaseAuditLog (
            Id INT IDENTITY(1,1) PRIMARY KEY,
            EventType NVARCHAR(100),
            ObjectType NVARCHAR(100),
            ObjectName NVARCHAR(256),
            SchemaName NVARCHAR(100),
            EventData XML,
            IslemTarihi DATETIME DEFAULT GETDATE(),
            KullaniciAdi NVARCHAR(256) DEFAULT SYSTEM_USER
        );
    END;
    
    -- Event data'yı al
    DECLARE @EventData XML = EVENTDATA();
    
    -- Audit log'a ekle
    INSERT INTO DatabaseAuditLog (
        EventType,
        ObjectType,
        ObjectName,
        SchemaName,
        EventData,
        IslemTarihi,
        KullaniciAdi
    )
    SELECT 
        @EventData.value('(/EVENT_INSTANCE/EventType)[1]', 'NVARCHAR(100)'),
        @EventData.value('(/EVENT_INSTANCE/ObjectType)[1]', 'NVARCHAR(100)'),
        @EventData.value('(/EVENT_INSTANCE/ObjectName)[1]', 'NVARCHAR(256)'),
        @EventData.value('(/EVENT_INSTANCE/SchemaName)[1]', 'NVARCHAR(100)'),
        @EventData,
        GETDATE(),
        SYSTEM_USER;
END;
