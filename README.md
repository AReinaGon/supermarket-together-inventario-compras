# Inventario y compras 0.8.1 · Supermarket Together

**[Descargar 0.8.1 para Windows](https://github.com/AReinaGon/supermarket-together-inventario-compras/releases/download/v0.8.1/InventarioCompras-0.8.1-Windows.zip)** · [Página de la versión](https://github.com/AReinaGon/supermarket-together-inventario-compras/releases/tag/v0.8.1)

Extrae el ZIP, guarda y cierra el juego y ejecuta **Instalar.cmd**. El anfitrión y
los invitados deben instalar **0.8.1** y reiniciar. Windows x64, BepInEx 5.4.23.6,
build del juego 26817640. Esta entrega es para probar los cambios dentro del juego;
se ha preparado sin arrancarlo.

## Corrección 0.8.1: aviso bajo el tejadillo

El aviso de la pausa usa la proximidad a la entrada y ya no se oculta porque haya
un techo encima. Funciona junto a las puertas también bajo el tejadillo del acceso.
Se incluyen los puntos de salida de clientes como referencia alternativa de entrada.
Pulsar la tecla lejos de la puerta muestra durante cuatro segundos qué falta, en
vez de ignorar la pulsación. Se mantienen los requisitos de manos libres, no estar
en un vehículo ni un menú, y esperar al final de las operaciones de inventario/guardado.

El registro confirma la tecla elegida y, al pulsarla, si se detecta la entrada,
qué llevas en la mano y si la conexión está lista. No registra nombres ni posiciones.

## Pausa en la puerta

Sal a la puerta del supermercado y deja libre la mano. Abajo a la izquierda aparece
la tecla para **fumarse un porro**. El mod busca una letra libre, empezando por **H**,
sin ocupar los controles del juego ni la tecla del selector de cajas. Pulsa una vez
para sacar el porro y encenderlo con un mechero. La animación sencilla muestra llama,
punta encendida y tres caladas con humo durante unos 12 segundos.

Pulsa otra vez para terminar. Se cancela al alejarte de la entrada, coger una caja o
herramienta, entrar en un vehículo, abrir un menú o comenzar un guardado. Puedes
seguir mirando y caminando. Las cajas guardadas en tu inventario se conservan;
solo se necesita tener libre la mano activa. Hay una breve espera entre pausas.

Los otros jugadores con 0.8.1 pueden ver el porro, el mechero y el humo. Usa objetos
visuales propios, sin equipar objetos nativos ni mover huesos del personaje. Es un
detalle cosmético: no cambia ventas, velocidad, dinero, inventarios ni estadísticas.
No se guarda en la partida. Al terminar o desconectarte se retiran los objetos y
las partículas. Se limita el número de partículas y no se crean cajas ni colisiones.

En `BepInEx/config/antonio.supermarkettogether.inventariocompras.cfg`, sección
`[Pausa]`: `Habilitada = true` activa la opción y `Tecla = None` deja elegir una letra
libre automáticamente. El aviso muestra siempre la tecla efectiva. Si el anfitrión
desactiva la pausa, se rechaza también para los invitados.

La lógica y los mensajes se han probado sin ejecutar el juego. La animación,
materiales y partículas necesitan comprobarse dentro de la partida; es una
animación de objetos sencillos, preparada sin nuevos modelos ni texturas externas.

## Qué hago ahora

Abre **Qué hago ahora** en Inventario y compras para ver los seis primeros productos
que puedes reponer con mercancía del almacén. Prioriza estantes vacíos, después los
que tienen poco producto y finalmente las reposiciones menos urgentes. Indica
cuántas unidades puedes sacar y permite abrir el detalle de cada producto.

**Ver todos por reponer** abre la lista completa con búsqueda y paginación. El botón
**Vista** alterna Por comprar, Reponer y Todos. La columna Reponer dice **Sacar N u.**;
en esa vista la preparación de pedidos se pausa para que puedas organizar tu trabajo.
Los pedidos siguen disponibles en Por comprar y se confirman desde Productos.

La duración del estante se estima solo con al menos tres días válidos y un último
día de ventas de ayer o anteayer. Con datos antiguos o escasos se usa el porcentaje
de llenado del estante. El cálculo usa lo colocado en estantes, no el stock total.
Pedidos, cajas en manos y vehículos se consultan aparte: no cuentan como almacén.

La lista es orientación para jugar: vosotros elegís las cajas, las lleváis y reponéis.
Se actualiza al consultar y desaparece la tarea al llenar el estante o agotar el
almacén. No añade reservas ni acciones automáticas, y conserva las compras y el
comportamiento de cajas de la versión anterior. Los empleados pueden seguir
trabajando mientras consultáis, por lo que las cantidades pueden cambiar.

## Jugadores: inventario de seis cajas

Seis huecos siempre visibles abajo a la derecha, con imagen del producto, nombre,
unidades restantes y caja activa resaltada. Los huecos se muestran también vacíos.
Una caja vacía sigue ocupando un hueco hasta que la dejes o recicles.

- Usa el clic habitual para encadenar la recogida de cajas sueltas, hasta seis.
- La rueda cambia de caja. El indicador muestra una tecla libre cercana a WASD:
  pulsar cambia de caja y mantener abre el selector. Suéltala para elegir.
- Al agotar una caja se prioriza otra del mismo producto. Para pasar a un producto
  diferente, suelta la acción principal antes de continuar.
- Colocar, soltar y reciclar usan los controles normales. No se usan F6 ni F7.
- Durante la confirmación de una caja o guardado puedes seguir caminando.

La animación muestra una sola caja en mano. Los otros huecos son inventario;
no se apilan seis modelos físicos sobre el personaje.

## Empleados: almacenamiento tres, los demás una

Solo el trabajo **Almacenamiento** recoge varias cajas: hasta tres contando la
activa. Los reponedores y los demás trabajos mantienen una caja. Las cargas
antiguas que excedan estos límites devuelven el sobrante sin borrar su mercancía.

Al pasar de almacenamiento a otra tarea, descansar, ser despedido o quedar
bloqueado, devuelve la caja activa, las adicionales y las vacías al almacén.
Primero usa huecos libres etiquetados con el producto y después huecos sin etiqueta.
No sobrescribe cajas ni etiquetas de otro producto. **Si no hay huecos compatibles,
deja el sobrante como cajas normales en la zona de sobrantes del almacén.**

El empleado libera toda su carga antes de asumir el nuevo trabajo. Solo se conserva
un modelo visual de caja; los anteriores se desactivan y separan antes de destruirse
para evitar modelos superpuestos. Un empleado con carga que no avance durante
30 segundos devuelve las cajas y reinicia su tarea.

## Pizarra más clara y compartida

La pestaña **Inventario y compras** aparece en la pizarra también para invitados.
El resumen muestra qué comprar, cuánto cuesta, cuándo se activa la compra y el
presupuesto disponible. El filtro inicial es **Por comprar**; **Todos** permite
consultar el catálogo. Incluye búsqueda, ordenación, ayuda y detalle por producto.

Se distinguen estantes y capacidad asignada, almacén, cajas sueltas, vehículos,
manos, ventas por día, días de cobertura, mercancía pagada pendiente y lista actual.

En compra por consumo, mínimo 2 días y objetivo 4 significa pedir al bajar de 2
para alcanzar 4. También se pueden usar unidades o cajas, reglas por producto,
presupuesto y reserva de dinero. **Llenar estantes** cubre la capacidad etiquetada
descontando todas las existencias, sin requerir historial.

Las ventas usan los últimos días completos con contadores válidos. Se omiten días
incompletos y no se inventan ventas históricas ausentes. Si hubo roturas de stock,
las ventas observadas pueden infravalorar la demanda.

La lista de compra se comparte entre los PCs con el mod. Se descuentan la mercancía
existente, los pedidos pagados y la lista para evitar duplicados. Los límites por
producto y de 1.000 cajas incluyen lo que ya hay en la lista. El botón explica el
motivo si no puede añadir. **Preparar una propuesta no compra: confirma en Productos.**
Se mantienen los permisos del invitado y se rechazan compras, eliminaciones o
ajustes basados en revisiones antiguas de la lista compartida.

## Guardado y recuperación

La carga de empleados se guarda en una clave propia dentro del guardado nativo y
se restaura una vez al cargar. La recuperación parcial conserva un cursor para no
repetir cajas. Los cambios de trabajo esperan al final del guardado.

Antes de guardar se pide a los jugadores confirmar su caja en mano. Si uno no
responde en 10 segundos, **se aplaza el guardado y se reintenta a los 2 segundos**;
no se escribe una instantánea incompleta. Si esto se repite, revisa que ambos PCs
usen la misma versión y que el invitado siga conectado. Al guardar y salir, espera
a que el juego termine el guardado. Las manos se pausan durante la captura, pero
caminar sigue disponible. Los guardados simultáneos se ponen en cola.

La carga de jugadores se materializa temporalmente en cajas normales al guardar y
se devuelve después del autoguardado. **Al recargar una partida, esas cajas de los
jugadores aparecen como cajas normales cerca de su posición guardada.** Las cajas
reales que ya estaban en el suelo se conservan; no se borran por parecer duplicadas.
La carga de los empleados necesita el mod para estar disponible.

## Instalación, ajustes y vuelta atrás

El instalador verifica la DLL, copia las partidas y mods locales en **Backups** y
prepara BepInEx oficial si hace falta, verificando su SHA256. No incluye partidas
ajenas. **COMPROBAR.cmd** revisa sin instalar. **Desactivar.cmd** desactiva el mod
con el juego cerrado; descarga antes las cajas del inventario de empleados.

Se conservan los umbrales por partida. En
`BepInEx/config/antonio.supermarkettogether.inventariocompras.cfg`:

- Empleados: `TransporteMultiple`, `MaximoCajas` (1–3, solo almacenamiento) y radio.
- Jugadores: `TransporteMultiple` y `SelectorCarga`. `None` busca una tecla cercana
  libre entre Q, R, Z, X, C, T, V, G y B; si no hay ninguna, queda la rueda.

Registro para incidencias: `BepInEx/LogOutput.log`. El paquete contiene fuentes y
pruebas propias, sin código ni DLL del juego. BepInEx se descarga desde su repositorio.

## Validación

Compilación con **0 errores y 0 advertencias**. **174.269 comprobaciones automáticas**
de lógica y mensajes superadas, con secuencias reproducibles: propiedad de cajas,
cantidades, cajas vacías, fallos de recogida, cargas antiguas, almacén lleno,
recuperación parcial, guardados aplazados y concurrentes, mensajes antiguos,
presupuestos, propuestas repetidas, historial nativo en modo lectura y codec Mirror.
Inspección de metadatos: 38 métodos objetivo presentes y patrón del límite de cajas
del autoguardado confirmado en el build instalado.

**No se ha arrancado el juego para validar esta entrega.** Queda la prueba de
animación, navegación, guardado/carga nativos y sincronización real entre dos PCs.
Consulta **PRUEBA-RAPIDA.txt**. Las comprobaciones de lógica no sustituyen esa prueba.

Para compilar, con .NET SDK 8 y las bibliotecas locales:

```powershell
dotnet build ./Source/StockAssistant.csproj -c Release -p:GameDir="C:/ruta/Supermarket Together" -p:BepCore="C:/ruta/Supermarket Together/BepInEx/core"
dotnet run --project ./Source/tests/Tests.csproj -c Release -- ./Source/test-results/history-test.json
```
