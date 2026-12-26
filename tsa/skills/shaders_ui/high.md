## Coste
Evita bucles largos y muchas lecturas de textura por pixel. Mueve calculos al vertex shader cuando no se note.
## Precision
Normaliza las normales interpoladas y protege divisiones, `pow` y raices de valores negativos o cero.
## Resoluciones
Prueba 16:9, vertical y ventana pequena. Nada en pixeles fijos que dependa de la pantalla.
## Orden de dibujo
Opacos, cielo, transparentes de atras hacia delante y por ultimo interfaz.
