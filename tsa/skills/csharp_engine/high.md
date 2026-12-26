## Arquitectura
`Engine/Runtime` no puede depender de `Engine/Editor` ni de `Engine/Api`.
## Rendimiento
Cero asignaciones por cuadro: nada de LINQ, cierres ni cadenas nuevas en `Update` o en el dibujado.
## Hilos
Escena y graficos solo se tocan en el hilo principal, mediante `MainThreadDispatcher`.
## Casos borde
Entidad destruida, `dt` igual a 0 o muy grande, listas vacias, NaN, recarga de scripts y cambio entre Play y Stop.
