# Iteraciones

## 01-01-2027: proveedores y órdenes de compra

**Qué se hizo**
- Proveedores, órdenes de compra con recepción parcial y corrección de la condición de carrera en el stock.

**Decisiones**
- `StockService` bloquea la fila con `FOR UPDATE` y exige una transacción abierta. Se probó sin el bloqueo: de 20 salidas simultáneas se aceptaban las 20 en vez de 10.
- Una recepción ordena los productos por id, para que dos recepciones a la vez no se bloqueen entre sí.

**Qué sigue**
- Pedidos de venta con eventos, y después las pantallas.
