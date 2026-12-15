-- Combos/packs armados al vender (café + media luna): sus componentes se suman a las estadísticas de venta (Ventas > Artículos)
-- y el combo no deja stock propio (un combo vendido solo descarga sus componentes).
-- Los combos se identifican por rubro: acá van los códigos de rubro (separados por coma) cuyos artículos son combos o packs
-- que se arman al vender (fórmula sin la marca "Artículo de producción"). Vacío = no se muestra el desglose.
-- Idempotente: solo inserta la clave si no existe; nunca pisa un valor ya configurado.
IF NOT EXISTS (SELECT 1 FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = N'COMBOS-RUBROS')
    INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR, DESCRIPCION, FechaHora_Grabacion)
    VALUES (N'STOCK', N'COMBOS-RUBROS', N'', N'Combos: códigos de rubro (separados por coma) de los artículos que son combos o packs armados al vender. Las unidades de sus componentes (café, medialuna) se suman a las ventas de cada componente y el combo no lleva stock propio. Vacío = sin combos.', GETDATE());
GO
