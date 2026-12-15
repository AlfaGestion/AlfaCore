---
description: Arma o actualiza el borrador de la nota de versión de AlfaCore y avisa qué manuales faltan
argument-hint: "[publicar]"
---

Argumento recibido: $ARGUMENTS

Las notas de versión las leen los clientes en la campana y en /novedades. Cada una es un HTML en
`src/AlfaCore/App_Data/novedades-sistema/` más su entrada en `NovedadesSistemaCatalogo`
(`src/AlfaCore/Models/NovedadesSistemaModels.cs`). Sin la entrada en el catálogo no la ve nadie.

## Sin argumento: preparar el borrador

1. **Punto de partida.** Mirá la última entrada del catálogo. Si en la carpeta hay un HTML sin registrar,
   ese es el borrador en curso: actualizalo, no crees otro.
2. **Cambios.** Revisá `git log` desde el último commit que tocó el borrador (o la última nota publicada).
3. **Filtrar.** Entra solo lo que un cliente nota al usar el sistema. Quedan fuera refactors, pruebas,
   infraestructura, herramientas internas y arreglos de algo que todavía no se había publicado.
4. **Verificar.** Un commit no prueba que la función esté disponible. Confirmalo en el código y marcá con
   `<!-- REVISAR: ... -->` lo que dependa de configuración, de un módulo contratado, de un script por base
   o de una prueba que falte.
5. **Redactar** con el mismo formato y tono de las notas anteriores: en segunda persona, por módulo, diciendo
   qué se puede hacer ahora y en qué menú está. Sin nombres de clientes, de bases ni detalles técnicos.
   El archivo se llama `AAAA-MM-DD__alfacore-N-N.html` y empieza con un comentario que dice que es un borrador.
6. **Manuales.** Para cada función incluida, verificá que el manual de su módulo (`src/AlfaCore/Docs/manual_*.md`)
   la explique. No los edites sin que te lo pidan: listá los que faltan.
7. **No registres la nota en el catálogo** ni hagas commit.

Al terminar, respondé corto: qué entró, qué quedó marcado con REVISAR y qué manuales faltan.

## Con `publicar`

1. Si quedan marcas REVISAR, mostralas y preguntá antes de seguir.
2. Quitá el comentario de borrador y agregá la entrada al principio de `NovedadesSistemaCatalogo.Todas`, con la
   fecha del día. Si el nombre del archivo tiene otra fecha, renombralo.
3. Compilá. La nota llega a los clientes recién con la próxima actualización: decilo, y no hagas commit, push
   ni deploy sin que te lo pidan.
