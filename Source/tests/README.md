# Pruebas sin iniciar Supermarket Together

El proyecto ejecuta directamente las clases de producción que gestionan inventarios,
recuperación, sesiones de guardado, cancelación de operaciones visuales, mensajes de
Mirror, compras e historial. No inicia Unity ni abre la partida.

Desde la carpeta del código fuente, con el SDK .NET 8 y el juego instalado:

```powershell
dotnet run --project tests/Tests.csproj -c Release -- test-results/history-test.json
```

Puede añadirse como segundo argumento un archivo `StoreFileNstats.es3`. Se lee
únicamente. El primer argumento es un archivo temporal que las pruebas crean y
sobrescriben; debe quedar dentro de una carpeta de pruebas.

`GameDir` puede configurarse mediante `-p:GameDir=...` si la instalación está en otra
ruta. Se usan las bibliotecas locales de Mirror y Newtonsoft del juego para probar
la codificación real de los mensajes; no se redistribuyen esas bibliotecas.

## Cobertura añadida en 0.9.1

- Datos de reposición del anfitrión e invitado equivalentes tras la codificación de
  pizarra real; consulta sin permiso de compra, nuevo stock y tareas completadas.
- La consulta conserva dinero, lista y permisos. La actualización visual automática
  de la ventana y el aviso de versiones requieren prueba en el juego.

## Cobertura añadida en 0.9.0

- Seis huecos fijos, rueda en ambos sentidos, hueco vacío seleccionable y Q FIFO
  entre cajas; recogida, reposición y autoguardado conservan posiciones y unidades.
- Dos jugadores alternando rueda, FIFO, recogidas, vaciado de cajas y guardado.
- Codec de huecos: selección vacía, ubicaciones estables y rechazo de huecos inválidos.
- Exterior sin distancia a la puerta, porches abiertos y límites del interior cubierto.
- Cálculo de pose de brazo que conserva ambas longitudes, limita el alcance y
  rechaza datos de un esqueleto no válido. La pose visual necesita prueba en Unity.

## Cobertura añadida en 0.8.0

- Activación de la pausa solo con manos libres, junto a la entrada y sin guardados
  ni operaciones de inventario pendientes; rechazo en vehículos y durante el cooldown.
- Cronología de encendido, tres caladas, humo y finalización a los 12 segundos.
- Tecla automática sin ocupar controles nativos ni el selector de cajas.
- Mensajes de inicio/final/rechazo con reloj compartido, codec Mirror real y rechazo
  de solicitudes repetidas o pertenecientes a otra partida.

La geometría, los materiales y las partículas requieren comprobarse dentro de Unity;
estas pruebas no renderizan la animación ni sustituyen la prueba con dos PCs.

## Cobertura añadida en 0.7.0

- Tareas de reposición que usan solo stock del almacén y capacidad etiquetada.
- Estantes vacíos primero, demanda reciente o nivel de llenado como orientación.
- Historial escaso, antiguo o incompleto no produce pronósticos de agotamiento.
- Consultar tareas conserva existencias, dinero, lista y propuestas de compra.
- Al completar la reposición desaparece la tarea sin registros adicionales.

## Cobertura de cajas y compras desde 0.6.0

- Interrupción de la recuperación antes y después de cada caja, con guardado JSON,
  carga y reintentos; conservación de unidades y cajas vacías.
- Continuidad de la recuperación en el suelo si vuelve el antiguo empleado.
- Conservación de cargas antiguas de seis cajas, tres para almacenamiento, una
  para los demás trabajos y seis para cada jugador.
- Devolución a huecos de almacén compatibles, preferencia por etiquetas del mismo
  producto, almacén lleno, cajas vacías y huecos visualmente ocupados.
- Dos jugadores alternando recogidas, selección de caja, reposición, descarga,
  peticiones con revisión antigua y destinos que fallan. Se comprueba cada unidad
  y que cada caja conserva exactamente un propietario.
- Cancelación de corutinas sustituidas, destrucción del jugador y errores visuales.
- Mensajes de inicio y final de guardado repetidos o antiguos; cancelación de una
  instantánea pendiente al terminar el guardado o cambiar de partida.
- Confirmaciones de guardado ausentes, reintentos sin escribir datos incompletos,
  guardados simultáneos, cierre del mundo y liberación de bloqueos ante errores.
- Límites de compra que incluyen la lista existente, pulsaciones repetidas y textos
  que distinguen presupuesto insuficiente de lista llena.

Las secuencias aleatorias usan semillas fijas para reproducir los fallos.

## Límites

Estas pruebas verifican la lógica y los mensajes serializados; los callbacks de
creación y destrucción física se sustituyen por destinos controlados. No prueban la
animación de Unity, el resultado físico de `NetworkServer.Spawn`, la navegación de
los empleados ni el tráfico real entre dos ordenadores. Tampoco ejecutan el ciclo
nativo completo de guardado cifrado y carga. La lectura de historial real y la
serialización JSON del bloque propio del mod son comprobaciones distintas.
