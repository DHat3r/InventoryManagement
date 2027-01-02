# Iteraciones

## 01-01-2027: proveedores y órdenes de compra

**Qué se hizo**
- Proveedores, órdenes de compra con recepción parcial y corrección de la condición de carrera en el stock.

**Decisiones**
- `StockService` bloquea la fila con `FOR UPDATE` y exige una transacción abierta. Se probó sin el bloqueo: de 20 salidas simultáneas se aceptaban las 20 en vez de 10.
- Una recepción ordena los productos por id, para que dos recepciones a la vez no se bloqueen entre sí.

**Qué sigue**
- Pedidos de venta con eventos, y después las pantallas.

## 01-01-2027: pedidos de venta con eventos

**Qué se hizo**
- Pedidos de venta (`/api/orders`), outbox, manejador idempotente y RabbitMQ opcional.
- La edición de stock de un producto ahora deja un Ajuste en el kardex; reactivación de proveedores; puertos de compose solo en 127.0.0.1.

**Decisiones**
- Outbox: el estado y el evento se guardan en la misma transacción, para no confirmar un pedido sin evento ni publicar uno que no existe.
- La falta de stock es un resultado (SinStock), no un error: se guarda y no se reintenta. Se revisa todo con las filas bloqueadas antes de descontar.
- Publicador en proceso por defecto: la API funciona sin broker.
- El consumidor devuelve los mensajes con `reject` y no con `nack`: en RabbitMQ 4 el `nack` no cuenta para `x-delivery-limit` y el mensaje se reintentaba sin fin (detectado con un test).
- Un mensaje mal formado va directo a la cola de fallidos.
- Un pedido trabado en EnProceso más de 2 minutos se puede reconfirmar: el manejador es idempotente, así que no descuenta dos veces.

**Qué sigue**
- Limpieza de `processed_messages`, que hoy solo crece.

## 01-01-2027: pantallas de compras, pedidos y proveedores

**Qué se hizo**
- Compras con recepción parcial, pedidos con su avance, proveedores y menú según el rol.
- Productos como etiquetas colgantes con código de barras; la etiqueta completa se pone amarilla si hay que reponer.
- La lista parte por lo que más falta para llegar al mínimo (`sortBy=shortage:desc`) y cada etiqueta dice cuántas unidades faltan.
- La búsqueda de productos y proveedores ya no distingue mayúsculas.

**Verificación**
- Recorrido en el navegador: compra recibida en dos partes, pedido sin stock, reposición, confirmación y despacho. También los cuatro roles, el modo oscuro y el ancho de un teléfono.
- Los códigos de barras de las 11 etiquetas se leyeron con ZXing desde una captura de pantalla. Falta probar con un lector físico.

**Decisiones**
- El código de barras se dibuja a un píxel por módulo: estirado al ancho de la etiqueta, las barras se deforman y no se lee.
- El panel es de uso interno: la etiqueta destaca el stock y deja el precio de venta como dato secundario.
- Un producto retirado o descontinuado no se marca para reponer.

**Qué sigue**
- El Comprador puede crear órdenes de compra, pero no ve productos, así que no puede agregar líneas. Falta decidir si se le muestra el nombre y el SKU.

## 01-01-2027: bloqueo por intentos y renovación de sesión

**Qué se corrigió**
- Con un bloqueo ya vencido, un solo error volvía a bloquear la cuenta.
- Los intentos durante el bloqueo lo alargaban, así que cualquiera podía dejar a alguien fuera.
- Los intentos simultáneos no se contaban todos.
- Varias renovaciones simultáneas con el mismo token entregaban varias sesiones (5 de 8 en la prueba).
- El login respondía más rápido si el usuario no existía, lo que revelaba qué cuentas hay.

**Decisiones**
- El contador y la rotación se hacen con un `UPDATE` condicionado: la base decide, sin bloquear filas a mano.
- Las pestañas se turnan para renovar. Sin eso, la que pierde cerraría la sesión de ambas.

**Límite conocido**
- El candado entre pestañas necesita HTTPS o `localhost`.
