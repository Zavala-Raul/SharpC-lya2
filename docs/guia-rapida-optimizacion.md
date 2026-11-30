# SharpC: guía rápida de optimización

## 1. La idea para demostrarlo

Pega un programa de la [guía completa](guia-demostracion-optimizacion-linea-por-linea.md) y abre **Código intermedio → Analizar y generar**. Cambia de **Original** a **Optimizado** y compara el resumen y el detalle de **Costo de ejecución**. Los ejemplos E1–E9 citados aquí se pueden copiar completos de esa guía.

Para explicar cada regla a la maestra, sigue el mismo orden: **qué mira → qué comprueba → qué cambia**. SharpC muestra la traducción; no ejecuta el programa.

## 2. Cómo trabaja cada optimización

### Local: calcular, sustituir y limpiar (E1–E3)

`ValoresLocales.Reescribir()` recibe los cuádruplos de un bloque y los lee **de arriba hacia abajo**.

- **Plegado:** ve `t1 = 3 * 4`. Como ambos números son conocidos, pide a `Plegar()` el literal `12` y deja `t1 = 12`. Si el cálculo puede fallar, como `1 / 0`, no lo sustituye.
- **Propagación:** recuerda que `t1` vale `12`. Al llegar a `vR = 2 + t1`, sustituye `t1` por `12`. Con los dos números a la vista, vuelve a plegar y deja `vR = 14`.
- **Identidades:** si ve `vX + 0`, no necesita saber cuánto vale `vX`. `Identidad()` le entrega `vX` y cambia la operación por una copia.
- **Subexpresión común:** al ver `vA = vX + vY`, anota dónde quedó el resultado. Si vuelve a encontrar `vX + vY` y comprueba que `vX`, `vY` y `vA` no cambiaron, deja `vB = vA` en vez de repetir la suma.

**¿Quién quita `t1 = 12`?** Al final, `EliminarCopiasMuertas()` recorre el código **hacia atrás**, revisando incluso los bloques siguientes. Como ya nadie lee `t1`, borra su copia. `IMP(vR)` permanece.

### Global: seguir los caminos y quedarse con lo que coincide (E4, E8)

1. `FlujoOptimizacion` recibe los cuádruplos, los agrupa en bloques y conecta cada salto con su destino. Así sabe de dónde viene y adónde puede ir cada bloque.
2. `ConstantesDeEntrada()` recorre los caminos y anota qué valores se conocen al salir de cada bloque. Si llega por dos caminos, **solo conserva lo que ambos aseguran**.
3. Si las dos ramas asignan `vA = 10`, entrega ese dato a `Reescribir()` en el bloque común. Allí `vA + 1` se convierte en `11`. Si una rama asigna `20`, no puede elegir un valor y conserva `vA + 1`.

### Mirilla: seguir una cadena de llamadas (E6)

1. `RedirigirDelegadas()` localiza las declaraciones `FUNCION` por su símbolo y revisa los cuádruplos de cada cuerpo. Busca el patrón «recibo parámetros, los paso en el mismo orden, llamo a otra función y devuelvo su resultado».
2. Anota quién delega en quién. Luego sigue esas relaciones: `fA → fB → fC`. Si `fC` hace trabajo propio, como imprimir o multiplicar, ahí se detiene. Solo sigue cadenas compatibles en tipos y padre léxico; si detecta un ciclo, no las redirige.
3. Vuelve a las llamadas originales, cambia `fA(5)` por `fC(5)` y quita los cuerpos intermediarios que ya no necesita. **El cuerpo de `fC` se queda donde estaba**. Si `fA` imprimiera algo propio, tampoco se quitaría.

### Mirilla de saltos: quitar caminos que nunca se toman (E5)

1. `SimplificarSaltos()` revisa `SALTO_FALSO`. Si su condición ya es `VDD`, nunca salta y lo quita. Si es `FALS`, siempre salta y lo vuelve incondicional.
2. Vuelve a revisar qué bloques son alcanzables y elimina las instrucciones de ramas a las que ya no se llega. Si un salto lleva a la etiqueta inmediatamente siguiente, también lo quita: con avanzar basta.
3. Devuelve si cambió el flujo. Si cambió, `Optimizar()` vuelve a construir el grafo y a calcular constantes.

### Bucles: calcular una vez antes de repetir (E7, E9)

1. `MoverUnaVez()` busca el salto que regresa a la cabecera del ciclo e identifica qué bloques forman parte de cada vuelta y por dónde se entra desde fuera.
2. Dentro del ciclo encuentra `t2 = vN / 2`. Comprueba que `vN` ya tenga un valor al entrar, que el ciclo no lo cambie y que pueda adelantar la división sin provocar un fallo aunque dé cero vueltas.
3. Mueve **el mismo cuádruplo** antes de la etiqueta a la que regresa el salto. `IMP(t2)` sigue dentro. En tres vueltas se imprime tres veces, pero la división se calcula una sola vez. En cambio, `vN / vD` se deja dentro si el divisor puede ser cero.

## 3. Del método a la pantalla

`MostrarCodigoIntermedio()` entrega los cuádruplos a `Optimizar()`. Las pasadas trabajan sobre una lista compartida: reemplazan, eliminan o mueven instrucciones y anotan el motivo. Al final, `Optimizar()` devuelve **el original y el optimizado** al formulario. `CalculadorCostoEjecucion.Calcular()` usa ambas versiones, los símbolos y los ciclos para llenar **Costo de ejecución**: bytes por variable, porcentaje de memoria dentro de su región y porcentaje de trabajo, con multiplicadores por iteración cuando el ciclo tiene límites constantes; si la condición depende de datos, marca `N/D`.

**Ruta corta para exponer:** E1 para mostrar cómo se encadenan las reglas y baja el trabajo; E4 para seguir dos caminos; E6 para mostrar una llamada directa; E7 y E9 para comparar cuándo es seguro mover una operación y cuándo no.
