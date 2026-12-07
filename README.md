# Inventario y compras · Supermarket Together

**[Descargar e instalar 0.4.1 para Windows](https://github.com/AReinaGon/supermarket-together-inventario-compras/releases/download/v0.4.1/InventarioCompras-0.4.1-Windows.zip)** · [Página de la versión](https://github.com/AReinaGon/supermarket-together-inventario-compras/releases/tag/v0.4.1)

Extrae el ZIP, guarda y cierra el juego, y ejecuta **Instalar.cmd**. El instalador localiza Steam, respalda las partidas locales y prepara BepInEx si hace falta. Después reinicia el juego. **Anfitrión e invitados deben instalar la misma versión.**

Incluye pizarra de métricas para invitados, lista de compra compartida, carga de hasta seis cajas y descarga de empleados antes del descanso o cambio de trabajo. **0.4.1 es experimental: compila y pasa pruebas de lógica, pero falta probar sus cambios en una partida real de dos PCs.**

Consulta **EMPIEZA-AQUI.txt** para instalar o **PEGAR-EN-CHATGPT.txt** para pedir ayuda. Las huellas están en manifest.json y en [SHA256SUMS.txt](https://github.com/AReinaGon/supermarket-together-inventario-compras/releases/download/v0.4.1/SHA256SUMS.txt).

El repositorio y el ZIP contienen el mod, sus fuentes y el instalador. BepInEx se descarga desde su repositorio oficial; las DLL del juego no se redistribuyen.

---

# Inventario y compras 0.4.1 · Supermarket Together

Experimental, Windows x64, BepInEx 5.4.23.6, preparado para el build 26817640. Anfitrión e invitados necesitan esta misma versión y reiniciar el juego.

## Correcciones 0.4.1: cajas de empleados
+
+- Se conserva un solo modelo visual de caja al cambiar de producto. Al desequipar, se retiran todos los modelos antiguos inmediatamente, antes de su destrucción diferida.
+- La carga de los empleados se guarda en una clave propia dentro de la partida nativa y vuelve a su empleado al cargar. El guardado ya no convierte esas cajas en cajas sueltas en el suelo.
+- Se excluyen del inventario del empleado las cajas que ya había entregado al almacén; la recuperación de una misma entrada es idempotente.
+- Los cambios de trabajo esperan al final del guardado y se protege el despido para no soltar y guardar a la vez la misma carga.
+- Las cajas reales que una versión anterior ya guardó en el suelo conservan su mercancía: no se borran ni se intentan identificar por posición o producto.
+
+## Pizarra para anfitrión e invitados

La sección **Inventario y compras** aparece también a los invitados en la pizarra del juego. El anfitrión envía las existencias, capacidad de estantes, almacén, ventas históricas, cobertura y mercancía pendiente de su propia partida. El invitado no necesita copiar ni tener los archivos de guardado del anfitrión. Los datos se actualizan aproximadamente cada dos segundos.

Los dos pueden consultar la tabla, cambiar reglas, preparar propuestas y usar una **lista de compra compartida** en Productos. Añadir, quitar o vaciar la lista se refleja en ambos PCs. La propuesta descuenta esa lista y las llegadas pagadas. La compra se confirma expresamente desde Productos; no se gasta dinero de forma automática.

El anfitrión procesa las modificaciones. Una lista desactualizada no permite borrar otra línea ni confirmar de nuevo un pedido ya cambiado. Si alguien modifica los ajustes mientras el otro los tiene abiertos, se pide reabrirlos antes de guardar. Durante una propuesta no se modifica ni compra una lista parcial. Se respeta el permiso de compras del invitado.

Los invitados que participan en la lista compartida necesitan este mod. Los clientes sin el mod mantienen el comportamiento nativo de su lista local y no se incluyen en esta sincronización. Esta versión anuncia sus funciones mediante la sala Steam; no añade el protocolo a salas ajenas ni a conexiones LAN sin ese anuncio.

## Cajas más fluidas

1. Apunta a una caja suelta y usa la acción principal habitual. La caja que llevabas se guarda y recoges la nueva. Repite hasta seis cajas en total.
2. Usa la **rueda del ratón** para cambiar de caja.
3. El indicador muestra una tecla libre cerca de WASD, elegida según tus asignaciones actuales del juego. Pulsarla cambia de caja; mantenerla abre un selector junto al centro de la pantalla. Pasa el ratón por una caja y suelta la tecla para elegirla. Escape cancela.
4. Coloca productos, guarda cajas en almacén, suéltalas o recíclalas con los controles normales. Al descargar sale la siguiente caja; se priorizan las que contienen el mismo producto.

No se usan F6 ni F7. La tecla se elige entre Q, R, Z, X, C, T, V, G y B, excluyendo las asignadas incluso en mapas desactivados del juego. Si ninguna está libre, queda la rueda. El selector permite guardar la caja actual para dejar las manos libres. La recogida encadenada afecta a cajas sueltas de productos normales; retirar cajas de estanterías sigue usando la interacción nativa.

Caminar y mirar permanecen disponibles durante la confirmación de un cambio de caja. Las acciones de la mano esperan brevemente al anfitrión. Las cajas vacías se conservan para reciclarlas. La animación nativa muestra una caja activa, no una pila física de seis.

Anfitrión e invitada deben actualizar juntos: la carga de 0.4.1 no negocia con 0.3.0.

## Empleados: descarga antes de descansar o cambiar de tarea

Los empleados de almacén y los reponedores pueden llevar hasta seis cajas por viaje. Buscan mercancía cercana que tenga destino y conservan sus cantidades. Las cajas adicionales cuentan como existencias para las propuestas de compra.

Antes de cambiar de trabajo o entrar en descanso/espera de final de tarea, se liberan **la caja activa, las adicionales y las vacías** como cajas normales recuperables en el suelo. Se comprueba el estado anterior del empleado para no duplicar mercancía que ya había depositado. Los retardos normales de colocación y mezcla no son descanso y mantienen la carga.

Si un empleado con cajas permanece 30 segundos sin moverse ni reducir o cambiar la carga, se libera todo y se reinicia su tarea. Esta recuperación evita retener mercancía indefinidamente ante rutas bloqueadas. No añade conducción ni aumenta su velocidad.

## Inventario y propuestas

La tabla distingue unidades en estantes y su capacidad etiquetada, almacén, cajas sueltas, vehículos y mercancía en manos. Muestra ventas por día, días de cobertura, pedidos pendientes, lista, unidades por caja y coste.

En **Pedido: por umbrales**, mínimo 2 días y objetivo 4 significa pedir al bajar de 2 para alcanzar 4. Las cajas ya disponibles, pagadas o en lista se descuentan. El botón explica si no hay propuesta por stock suficiente, presupuesto, falta de historial o mercancía pendiente.

**Pedido: llenar estantes** cubre la capacidad de los huecos etiquetados descontando todas las existencias y pedidos. Funciona sin historial; las cajas completas pueden dejar un sobrante.

Las ventas se calculan sobre los últimos días completos con contadores válidos, no sobre el día actual. El guardado del juego registra las estadísticas después de incrementar el día; se corrige esa diferencia. Los días vacíos o con ventas monetarias y contadores de productos en cero se consideran incompletos. No se inventan los datos históricos ausentes. Las roturas de stock pueden reducir la media observada.

## Instalación y configuración

Guarda y cierra el juego en ambos PCs. Extrae el ZIP y ejecuta **Instalar.cmd**. El instalador localiza Steam, verifica la DLL, hace copia de las partidas y mods locales en Backups y descarga BepInEx oficial si hace falta. Después el anfitrión abre su partida y el invitado se une.

Los umbrales anteriores se conservan. Se guardan por partida en BepInEx/config/InventarioCompras del anfitrión, con copia .bak al cambiar. El invitado modifica esos mismos ajustes a través del anfitrión.

En BepInEx/config/antonio.supermarkettogether.inventariocompras.cfg:
- Empleados: TransporteMultiple, MaximoCajas (1–6), RadioRecogida.
- Jugadores: TransporteMultiple y SelectorCarga. None elige automáticamente una tecla cercana libre. No se aceptan las antiguas teclas F6/F7 como selector.

La carga de empleados se conserva como datos dentro del guardado nativo, sin soltarla durante el guardado. Se restaura una sola vez cuando ya están cargados el almacén, las tareas y los empleados. Si el empleado original ya no existe, la mercancía se recupera una sola vez en la zona de empleados. Esta carga necesita el mod para estar disponible. La carga de jugadores mantiene el mecanismo anterior de materialización temporal y restauración. Si se desconecta un invitado, se dejan sus cajas guardadas cerca de su última posición. El límite nativo de 250 cajas del autoguardado se amplía para incluir toda la carga materializada.

Para desactivar: cierra el juego y ejecuta **Desactivar.cmd**. Conserva partidas, BepInEx y configuración. Registro: BepInEx/LogOutput.log.

## Validación

Compila contra las DLL locales con cero errores y advertencias. Pasan **26.311 comprobaciones de lógica y mensajes**: conservación de unidades, capacidad, recogida encadenada, selección, presupuestos, propuestas repetidas, datos reales de historial en modo lectura, fragmentación de métricas, codec Mirror real, revisión de compra compartida y conflictos de ajustes.

En las versiones anteriores se probaron los pedidos y la carga; una invitada confirmó la carga de 0.3.0. El registro confirma empleados transportando varias cajas. **Las funciones de 0.4.1 aún requieren una prueba real con los dos PCs conectados**, incluidos la pizarra compartida, el guardado y la descarga de empleados. Las pruebas de lógica no sustituyen esa prueba.

Prueba recomendada: entrar ambos; comprobar mismo stock y lista; añadir una propuesta una vez; confirmar desde uno y comprobar el descuento en ambos; recoger dos cajas, descargar y cambiar de empleado a Descanso. Después guardar y recargar.

## Código fuente

Source contiene solo código original del mod y sus pruebas, sin DLL ni código del juego. Para compilar usa .NET SDK 8 y las DLL del juego y BepInEx:

```powershell
dotnet build .\Source\StockAssistant.csproj -c Release -p:GameDir="C:\ruta\Supermarket Together" -p:BepCore="C:\ruta\Supermarket Together\BepInEx\core"
dotnet run --project .\Source\tests\Tests.csproj -c Release -- .\Source\test-results\history-test.json
```
