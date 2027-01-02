# InventoryManagement

[![CI](https://github.com/DHat3r/InventoryManagement/actions/workflows/ci.yml/badge.svg)](https://github.com/DHat3r/InventoryManagement/actions/workflows/ci.yml)

> API REST de gestión de inventario para pymes: catálogo de productos, movimientos de stock con kardex valorizado y control de acceso según el rol de cada persona (Admin, Inventario, Contador, Comprador).

![Endpoints de la API en Swagger UI](docs/swagger.png)

## Funcionalidades

- **Catálogo:** categorías jerárquicas (con vista de árbol) y productos, con búsqueda, filtros por precio y fecha, orden por varios campos y paginación.
- **Aprobación de productos:** Inventario propone altas, ediciones y retiros; Admin aprueba; el precio lo define Admin.
- **Stock y kardex:** entradas, salidas y ajustes; historial de movimientos por producto y resumen valorizado. No permite una salida mayor al stock disponible. Las salidas se bloquean para productos no aprobados o retirados.
- **Compras:** proveedores y órdenes de compra con recepción total o parcial; cada recepción entra al kardex con el costo de la orden.
- **Pedidos de venta:** borrador, confirmación, despacho y cancelación. El stock se descuenta en segundo plano mediante un evento (patrón outbox): todo el pedido o nada. El precio queda congelado en el pedido.
- **Eventos:** funcionan dentro de la API por defecto, o a través de RabbitMQ con reintentos y cola de mensajes fallidos.
- **Alertas:** listado de productos bajo su stock mínimo.
- **Autenticación:** JWT con refresh tokens que rotan en cada uso y se pueden revocar (logout, cambio de contraseña). Cinco intentos fallidos bloquean la cuenta 15 minutos.
- **Roles y permisos:** 4 roles de negocio; cada endpoint exige el rol que corresponde.
- **Auditoría:** cada registro guarda quién lo creó y quién lo modificó; cada movimiento, quién lo registró.
- **Usuarios:** administración de usuarios con validación de RUT chileno.
- **Operación:** health checks, límite de peticiones por minuto, logs estructurados en JSON y errores en formato estándar (RFC 7807).

### Permisos por rol

Se separan dos tipos de dinero: el **valor de ingreso** (costo de compra), que Inventario necesita para revisar lo que recibe, y el **valor de venta** (precio y margen), que es información comercial. Inventario no ve el segundo, para evitar fugas de datos y que se confunda con el costo.

| Acción | Admin | Inventario | Contador | Comprador |
|--------|:-----:|:----------:|:--------:|:---------:|
| Ver productos, stock y costo | ✅ | ✅ | ✅ | — |
| Ver precio de venta y margen (y filtrar u ordenar por precio) | ✅ | — | ✅ | — |
| Crear productos | ✅ con precio | ✅ queda pendiente | — | — |
| Editar productos | ✅ | ✅ propone el cambio (si ya está aprobado) | — | — |
| Crear y editar categorías | ✅ | ✅ | — | — |
| Aprobar o rechazar productos y solicitudes | ✅ | — | — | — |
| Retirar de la venta | ✅ directo | ✅ con aprobación | — | — |
| Reactivar y descontinuar productos (`DELETE` descontinúa) | ✅ | — | — | — |
| Eliminar categorías | ✅ | — | — | — |
| Registrar entradas | ✅ | ✅ | — | ✅ |
| Registrar salidas y ajustes | ✅ | ✅ | — | — |
| Crear proveedores, y crear, enviar, recibir y cancelar órdenes de compra | ✅ | ✅ | — | ✅ |
| Desactivar y reactivar proveedores | ✅ | — | — | — |
| Ver pedidos de venta | ✅ | ✅ sin precios | ✅ | — |
| Crear, editar, confirmar, despachar y cancelar pedidos | ✅ | ✅ | — | — |
| Ver kardex (historial con costo unitario) | ✅ | ✅ | ✅ | — |
| Ver kardex valorizado (resumen) | ✅ | — | ✅ | — |
| Administrar usuarios | ✅ | — | — | — |

Las reglas se aplican en la API (por ejemplo, el precio llega en `null` a Inventario); el panel web solo oculta lo que cada rol no puede usar.

### Estados de un producto

Un producto tiene tres dimensiones independientes:

| Dimensión | Valores | ¿Se guarda? | Quién la cambia |
|-----------|---------|:-----------:|-----------------|
| Aprobación | Pendiente, Aprobado, Rechazado | Sí | Inventario crea o corrige (vuelve a Pendiente); Admin aprueba o rechaza |
| Vigencia | Activo, Retirado, Descontinuado | Sí (reemplaza a `IsActive`) | Admin retira, reactiva y descontinúa; Admin aprueba el retiro que pide Inventario |
| Disponibilidad | Sin stock, Stock bajo | No, se calcula del stock | Los movimientos de stock |

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Pendiente: Inventario crea (sin precio)
    [*] --> Aprobado: Admin crea (con precio)
    Pendiente --> Aprobado: Admin aprueba y define el precio
    Pendiente --> Rechazado: Admin rechaza
    Rechazado --> Pendiente: Inventario corrige
    state Aprobado {
        direction LR
        [*] --> Activo
        Activo --> Retirado: Admin retira / aprueba el retiro
        Retirado --> Activo: Admin reactiva
        Activo --> Descontinuado: Admin descontinúa
    }
```

Mientras Inventario espera la aprobación de un retiro, el producto se muestra *Posiblemente no disponible* y no admite salidas.

### Flujo de un pedido de venta

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Borrador
    Borrador --> EnProceso: confirm (202)
    SinStock --> EnProceso: confirm
    EnProceso --> EnProceso: confirm tras 2 minutos (reintento)
    EnProceso --> Confirmado: hay stock, se descuenta todo
    EnProceso --> SinStock: falta stock, no se descuenta nada
    Confirmado --> Despachado: dispatch
    Borrador --> Cancelado: cancel
    SinStock --> Cancelado: cancel
    Confirmado --> Cancelado: cancel, devuelve el stock
```

```mermaid
sequenceDiagram
    participant C as Cliente
    participant A as API
    participant DB as PostgreSQL
    participant D as Despachador del outbox
    participant R as RabbitMQ (opcional)
    participant H as Manejador

    C->>A: POST /api/orders/{id}/confirm
    A->>DB: estado EnProceso + evento (misma transacción)
    A-->>C: 202 Accepted
    D->>DB: toma eventos pendientes (SKIP LOCKED)
    D->>R: publica pedido.confirmado
    R->>H: entrega
    H->>DB: marca el mensaje, bloquea y descuenta
    C->>A: GET /api/orders/{id}
    A-->>C: Confirmado o SinStock
```

Sin RabbitMQ, el despachador llama al manejador directamente. La entrega es "al menos una vez" y el manejador es idempotente, así que un mensaje repetido no descuenta dos veces.

### Endpoints principales

| Recurso | Endpoints |
|---------|-----------|
| Auth | `POST /api/auth/login` · `refresh` · `logout` · `change-password` · `GET /api/auth/me` |
| Categorías | CRUD en `/api/categories` · `GET /api/categories/tree` |
| Productos | CRUD en `/api/products` · `GET /low-stock` · `PATCH /{id}/stock` |
| Kardex | `POST /api/products/{id}/movements` · `GET /{id}/kardex` · `GET /{id}/kardex/summary` |
| Aprobación | `POST /{id}/approve` · `reject` · `withdraw` · `reactivate` |
| Solicitudes | `GET /api/product-change-requests` · `POST /api/product-change-requests/{id}/approve` · `/reject` (solo Admin) |
| Proveedores | CRUD en `/api/suppliers` · `POST /{id}/reactivate` |
| Órdenes de compra | `GET` · `POST /api/purchase-orders` · `PUT /{id}` · `POST /{id}/send` · `receive` · `cancel` |
| Pedidos de venta | `GET` · `POST /api/orders` · `GET` · `PUT /{id}` · `POST /{id}/confirm` · `dispatch` · `cancel` |
| Usuarios | CRUD en `/api/users` (solo Admin) |
| Salud | `GET /health` · `/health/ready` · `/health/live` |

La documentación completa, con ejemplos, está en Swagger.

## Stack

| Capa | Tecnología |
|------|------------|
| Backend | C# · ASP.NET Core 8 (Minimal APIs) |
| Frontend | React 19 · TypeScript · Vite · React Router |
| Base de datos | PostgreSQL 16 · Entity Framework Core 8 |
| Validación y mapeo | FluentValidation · Mapster |
| Seguridad | JWT Bearer · BCrypt · rate limiting nativo de .NET |
| Observabilidad | Serilog · Health Checks |
| Documentación | Swagger / OpenAPI (Swashbuckle) |
| Tests | xUnit · FluentAssertions · Testcontainers |
| Infraestructura | Docker · Docker Compose |

## Cómo ejecutarlo

Requisitos: [Docker](https://www.docker.com/) y, para la opción A, el [SDK de .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
git clone https://github.com/DHat3r/InventoryManagement.git
cd InventoryManagement
cp .env.example .env
```

### Opción A: base en Docker, API local (recomendada para desarrollar)

```bash
docker compose up -d
cd InventoryManagement.Api
dotnet run
```

Swagger queda en `http://localhost:5263/swagger`. Al arrancar en modo Development, la API aplica las migraciones y crea el usuario administrador (configurado en `AdminSeed` de `appsettings.Development.json`).

### Opción B: todo en Docker

```bash
docker compose --profile api up -d --build
```

La API queda en `http://localhost:5263`. Al arrancar aplica las migraciones (`DATABASE_MIGRATE_ON_STARTUP=true` en `.env`) y crea el usuario administrador con las variables `ADMIN_*`. Con el `ASPNETCORE_ENVIRONMENT=Production` por defecto, Swagger está desactivado; para verlo, cámbialo a `Development` en `.env`.

> `POSTGRES_PASSWORD`, `JWT_SECRET` y `ADMIN_PASSWORD` son obligatorios: si faltan en `.env`, `docker compose` se detiene con un error. Los valores de `.env.example` son solo para desarrollo; cámbialos en cualquier otro entorno.

### RabbitMQ

Por defecto (`Messaging__Enabled=false`) los eventos se procesan dentro de la API y no hace falta RabbitMQ. Para usarlo en Docker, define `MESSAGING_ENABLED=true` y `RABBITMQ_PASSWORD` en `.env`, y levanta `docker compose --profile api --profile messaging up -d --build`; RabbitMQ no publica puertos. Para usar un broker propio con `dotnet run`, define `Messaging__Enabled=true`, `Messaging__Host`, `Messaging__Port`, `Messaging__UserName` y `Messaging__Password`.

Los mensajes que fallan 5 veces, o que llegan mal formados, quedan en la cola `inventory.orders.failed`. Si un pedido lleva más de 2 minutos en EnProceso, `confirm` lo vuelve a intentar sin riesgo de descontar dos veces.

Los puertos de PostgreSQL y de la API solo se publican en `127.0.0.1`.

### Frontend (panel web)

Con la API corriendo en `http://localhost:5263` (opción A o B), en otra terminal:

```bash
cd frontend
npm install
npm run dev
```

El panel queda en `http://localhost:5173`: productos como etiquetas con su código de barras, kardex con registro de movimientos, compras con recepción parcial, pedidos de venta, proveedores y aprobaciones. Cada persona ve solo las secciones de su rol. En desarrollo, Vite reenvía las peticiones `/api` a la API (proxy), así que no hace falta configurar CORS.

> Vite no funciona si la ruta de la carpeta contiene `#` (por ejemplo `c#/`). En ese caso usa `npm run build` y `npm run preview` (puerto 4173), o clona el repo en una ruta sin `#`.

El panel sigue el modo claro u oscuro del sistema. El código de barras es Code 39: un lector conectado al equipo escribe el SKU en el buscador. Si el SKU tiene caracteres que Code 39 no admite, como la ñ, se muestra solo el texto.

![Productos como etiquetas colgantes: primero los que están bajo su stock mínimo, con las unidades que faltan](docs/panel-productos.png)

| Recepción de una compra | Pedido sin stock suficiente |
|-----------|-----------------------|
| ![Orden de compra enviada, con las cantidades por recibir](docs/panel-compra.png) | ![Pedido detenido, con el producto que falta](docs/panel-pedido-sin-stock.png) |
| **Kardex** | **Pedido despachado, en modo oscuro** |
| ![Cifras del stock y registro de movimientos de un producto](docs/panel-kardex.png) | ![Pedido con todos sus pasos cumplidos](docs/panel-pedido-oscuro.png) |

## Tests

```bash
cd InventoryManagement.Tests
dotnet test
```

Requiere Docker en ejecución. Hay 128 tests del backend:

- **16 unitarios** de los validadores (FluentValidation sobre EF Core InMemory).
- **112 de integración** que levantan la API completa contra un PostgreSQL real en un contenedor (Testcontainers): auth, categorías, productos, movimientos de stock, permisos por rol, aprobación de productos, compras y pedidos de venta, incluido el paso por un RabbitMQ real.

El frontend tiene 5 tests, del código de barras y del nivel de stock: `npm test` dentro de `frontend`.

### Integración continua

Cada push a `main` y cada pull request corren [el workflow de CI](.github/workflows/ci.yml):

- **Backend:** build, chequeo de migraciones pendientes (falla si un cambio en las entidades no tiene migración), tests y reporte de cobertura (69,7 % de líneas, sin contar migraciones). El resumen aparece en la página de cada ejecución y el reporte HTML queda como artifact.
- **Frontend:** `npm ci`, lint, build y tests.

## Arquitectura

La API es el único punto de acceso a los datos: cualquier cliente (el panel React de `frontend/`, Swagger o Postman) se comunica con ella por HTTP, y ella es la única que habla con la base de datos.

```mermaid
flowchart LR
    C["Cliente<br/>frontend · Swagger · Postman"] -->|"HTTP + JWT"| M

    subgraph API["InventoryManagement.Api (.NET 8)"]
        M["Middleware<br/>errores · rate limiting · CORS · auth"] --> E["Endpoints<br/>Minimal APIs"]
        E --> V["Validación<br/>FluentValidation"]
        E --> EF["EF Core"]
    end

    EF --> DB[("PostgreSQL 16<br/>contenedor Docker")]
```

Cada petición pasa por estas capas:

1. **Middleware:** captura errores y los devuelve en formato estándar (ProblemDetails), limita las peticiones por minuto y valida el token JWT.
2. **Endpoints:** comprueban que el rol del usuario tenga permiso, reciben DTOs (nunca las entidades directamente) y aplican las reglas de negocio, por ejemplo rechazar una salida si no hay stock suficiente.
3. **Validación:** revisa los datos antes de tocar la base (formato, SKU único, que la categoría exista).
4. **EF Core:** traduce las operaciones a SQL. Un movimiento de stock y la actualización del inventario se guardan en una misma transacción, para que el kardex nunca quede descuadrado.

En desarrollo, PostgreSQL corre en Docker y la API con `dotnet run`; con `docker-compose --profile api` ambos corren en contenedores.

## Decisiones técnicas

- **Minimal APIs y no controladores:** menos código repetitivo y es el estilo moderno de .NET. Para que no crezca todo en `Program.cs`, cada módulo vive en `Endpoints/` (`CategoryEndpoints`, `ProductEndpoints`, `KardexEndpoints`, `AuthEndpoints`, `UserEndpoints`) como un método de extensión `app.MapXxxEndpoints()`; `Program.cs` queda solo con la configuración.
- **JWT propio y no ASP.NET Identity:** el modelo de usuario necesita RUT y roles de negocio propios, e Identity trae muchas tablas y flujos que no se usan. Hacerlo a mano también deja claro cómo funciona cada paso.
- **Refresh tokens guardados como hash (SHA-256):** si alguien leyera la base de datos, no podría usar los tokens. Cada refresh invalida el token anterior, y de varias renovaciones simultáneas con el mismo token solo pasa una. En la web, un candado entre pestañas evita que compitan entre sí.
- **Testcontainers y no InMemory para integración:** InMemory no se comporta como PostgreSQL (transacciones, índices únicos, claves foráneas). Probar contra la base real evita falsos positivos.
- **Cantidad siempre positiva en los movimientos:** el tipo (entrada, salida, ajuste) define el signo, como en contabilidad. Así los reportes no dependen de interpretar números negativos.
- **DTOs separados de las entidades:** la API no expone el modelo de la base, y cambiarlo no rompe a los clientes.
- **Errores en formato ProblemDetails (RFC 7807):** todos los errores tienen la misma forma y un identificador de correlación, lo que facilita manejarlos en un frontend y rastrearlos en los logs.
- **Estados separados y calculados:** aprobación, vigencia y disponibilidad son dimensiones distintas (un producto puede estar aprobado y sin stock a la vez); lo que se deriva de otros datos (sin stock, posiblemente no disponible) se calcula en la consulta en vez de guardarse, para que nunca quede desincronizado.

## Qué mejoraría con más tiempo

- **Migraciones en un despliegue real:** hoy la API migra al arrancar, lo que basta para una instancia. Con varias instancias conviene un paso de migración aparte (por ejemplo, un migration bundle en el pipeline).
- **Más tests:** servicios (auth, movimientos) y endpoints de usuarios.
- **Frontend:** contenedor propio (nginx) en `docker-compose`, tests de componentes y pantallas de categorías y usuarios.
- **Siguiente etapa:** caché con Redis, despliegue público con Swagger visible.

## Autor

Leandro · [GitHub](https://github.com/DHat3r)
