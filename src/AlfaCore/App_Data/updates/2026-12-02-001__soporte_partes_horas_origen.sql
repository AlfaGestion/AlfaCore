-- Partes de horas automaticos desde las sesiones de IA del puesto de soporte (Claude Code / Codex).
--
-- Origen        : MANUAL (cargado en AlfaCore) / CLAUDE / CODEX.
-- ClaveExterna  : identifica el tramo de sesion que genero el parte (origen:sesion:tramo). La API
--                 /api/soporte/parte-horas reenvia el mismo tramo varias veces mientras la sesion sigue
--                 activa: con la clave actualiza el parte en vez de duplicarlo.
-- FechaHoraDesde/Hasta : primer y ultimo momento con actividad del tramo (informativo).
-- Idempotente; si la tabla no existe en esta base no hace nada.

IF OBJECT_ID(N'dbo.ALFACORE_PARTES_HORAS', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.ALFACORE_PARTES_HORAS', N'Origen') IS NULL
    ALTER TABLE dbo.ALFACORE_PARTES_HORAS ADD Origen nvarchar(20) NULL;
GO

IF OBJECT_ID(N'dbo.ALFACORE_PARTES_HORAS', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.ALFACORE_PARTES_HORAS', N'ClaveExterna') IS NULL
    ALTER TABLE dbo.ALFACORE_PARTES_HORAS ADD ClaveExterna nvarchar(120) NULL;
GO

IF OBJECT_ID(N'dbo.ALFACORE_PARTES_HORAS', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.ALFACORE_PARTES_HORAS', N'FechaHoraDesde') IS NULL
    ALTER TABLE dbo.ALFACORE_PARTES_HORAS ADD FechaHoraDesde datetime NULL;
GO

IF OBJECT_ID(N'dbo.ALFACORE_PARTES_HORAS', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.ALFACORE_PARTES_HORAS', N'FechaHoraHasta') IS NULL
    ALTER TABLE dbo.ALFACORE_PARTES_HORAS ADD FechaHoraHasta datetime NULL;
GO

IF OBJECT_ID(N'dbo.ALFACORE_PARTES_HORAS', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ALFACORE_PARTES_HORAS') AND name = N'UX_ALFACORE_PARTES_HORAS_ClaveExterna')
    EXEC(N'CREATE UNIQUE INDEX UX_ALFACORE_PARTES_HORAS_ClaveExterna ON dbo.ALFACORE_PARTES_HORAS (ClaveExterna) WHERE ClaveExterna IS NOT NULL;');
GO
