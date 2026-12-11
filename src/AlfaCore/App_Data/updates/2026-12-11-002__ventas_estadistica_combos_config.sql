-- Ventas > Artículos: las unidades de los componentes de un combo se suman a las estadísticas de venta.
-- Los combos se identifican por rubro: acá van los códigos de rubro (separados por coma) cuyos artículos son combos o packs
-- que se arman al vender (fórmula sin la marca "Artículo de producción"). Vacío = no se muestra el desglose.
-- Idempotente: solo inserta la clave si no existe; nunca pisa un valor ya configurado.
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'ESTADISTICA-COMBOS-RUBROS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'VENTAS', N'ESTADISTICA-COMBOS-RUBROS', N'', N'Estadística de ventas por artículo: códigos de rubro (separados por coma) de los artículos que son combos o packs armados al vender. Las unidades de sus componentes (café, medialuna) se suman a las ventas de cada componente. Vacío = sin desglose.', GETDATE());
GO
