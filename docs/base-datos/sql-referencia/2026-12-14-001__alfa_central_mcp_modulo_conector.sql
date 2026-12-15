/*
    2026-12-14 · ALFA_CENTRAL: el conector (AlfaCore.Mcp) exige el módulo CONECTOR_IA, así que su login
    necesita leer qué módulos tiene cada cliente. Solo esas columnas. Idempotente.
    Correr ANTES de publicar el conector:
    sqlcmd -S <servidor> -d ALFA_CENTRAL -v MCP_AUTH_LOGIN="mcp_auth_rw" -f i:65001 -i <este archivo>
*/
GRANT SELECT ON OBJECT::[dbo].[Modulos]        ([Id], [Codigo])                                   TO [$(MCP_AUTH_LOGIN)];
GRANT SELECT ON OBJECT::[dbo].[ClienteModulos] ([IdCliente], [IdModulo], [Estado], [PruebaVenceUtc]) TO [$(MCP_AUTH_LOGIN)];
GO
