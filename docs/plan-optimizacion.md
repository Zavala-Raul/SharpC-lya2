# Unidad 3: contrato y plan de optimización

La optimización trabaja sobre el [contrato de código intermedio](plan-codigo-intermedio.md). El criterio para aceptar una regla es conservar el comportamiento observable y justificar el beneficio con métricas explícitas. El [recorrido desde tres perspectivas](flujo-optimizacion-tres-perspectivas.md) explica las reglas con ejemplos reproducibles.

| Fase | Estado | Alcance |
| --- | --- | --- |
| 1. Optimización local y comparación | Implementada | Regiones lineales, constantes tipadas, identidades enteras, subexpresiones comunes y eliminación de copias temporales comprobablemente sin uso. Comparación Original / Optimizado y métricas estáticas de IR y P. |
| 2. Flujo global y mirilla | Implementada | CFG por `INI` y función, propagación de constantes hacia adelante y vivacidad de temporales hacia atrás. Ramas inalcanzables, simplificación de saltos y redirección de llamadas a delegadas de firma y padre léxico compatibles. |
| 3. Ciclos | Implementada con alcance conservador | Dominadores, ciclos naturales y movimiento de cálculos temporales seguros a una entrada exclusiva existente. Se comprueba que adelantar el cálculo no cambie el comportamiento con cero iteraciones. |

## Límites para extender las reglas

- Tratar llamadas, lectura, impresión, servicios, orden de argumentos y capturas como observables. La lógica de SharpC evalúa ambos operandos en orden; no convertirla en cortocircuito.
- Mantener las promociones en la etapa original del cálculo. Para `ENT` se pliegan operaciones constantes solo si su resultado cabe en un entero de 32 bits. Preservar las operaciones dudosas: desbordamiento, división por cero, `DEC`, potencia y `NUL`.
- No inferir SSA: un temporal puede ser leído y redefinido en la misma instrucción. La asignación a una variable no es eliminable solo porque no se use dentro del bloque.
- Contar instrucciones y accesos por separado de la altura de evaluación. Memoria de marcos, llamadas y registros físicos requerirían un modelo adicional. Medir el beneficio sobre ambas representaciones y comprobar equivalencia con las pruebas.

SSA, reducción de intensidad y desenrollado quedan por confirmar como requisitos de implementación de la unidad.
