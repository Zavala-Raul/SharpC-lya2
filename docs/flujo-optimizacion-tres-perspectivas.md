# Optimización en SharpC: tres perspectivas

Para preparar la demostración con la maestra, usa la [guía con nueve ejemplos y explicación del código línea por línea](guia-demostracion-optimizacion-linea-por-linea.md).

1. [Como si tuvieras 13 años](#1-como-si-tuvieras-13-años): qué cambia y cómo verlo.
2. [Para responder al profesor](#2-para-responder-al-profesor): reglas, métodos y costo.
3. [Para tomar las riendas del proyecto](#3-para-tomar-las-riendas-del-proyecto): recorrido, contratos y pruebas.

## 1. Como si tuvieras 13 años

Imagina que una receta dice «multiplica 3 por 4 y suma 2». Si los números ya están escritos, puedes anotar «usa 14» y ahorrarte dos pasos. SharpC hace lo mismo con las instrucciones que acaba de generar:

```text
INI {
    ENT vR = 2 + 3 * 4;
    IMP(vR);
}
```

| Original | Optimizado |
| --- | --- |
| `t1 = 3 * 4` | — |
| `vR = 2 + t1` | `vR = 14` |
| `IMP(vR)` | `IMP(vR)` |

En **Código intermedio**, pulsa **Analizar y generar** y cambia el selector de **Original** a **Optimizado**. El resumen y el detalle de la pestaña **Costo de ejecución** muestran el impacto dinámico estimado de cada versión. **Notaciones** sigue mostrando cómo escribiste la expresión: `vR = (2 + (3 * 4))`.

La clave es saber cuándo puedes confiar en un dato. Después de `LEER(vR)`, el compilador ya no puede asumir que `vR` vale 14. El valor entonces depende de lo que alguien introduzca al ejecutar el programa.

Ahora también se hacen tres cambios que requieren mirar más allá de esa operación:

- **Global:** si los dos caminos de un `SI/SINO` dejan `vR` en `10`, después del `SI` se puede convertir `vR + 1` en `11` aunque no sepamos qué camino se tomó.
- **Mirilla:** si `fA(x)` solo devuelve `fB(x)` y ambas tienen los mismos tipos y el mismo padre léxico, `fA(5)` puede convertirse en `fB(5)`. También se quitan los saltos que solo van a la etiqueta inmediatamente siguiente.
- **Bucles:** en un `MIENT` que no cambia `vN`, se puede preparar `vN / 2` una vez antes de la etiqueta de repetición. Se sigue imprimiendo el resultado dentro del bucle, solo cuando entra.

## 2. Para responder al profesor

**¿En qué etapa ocurre?** Después del análisis y la generación de cuádruplos. `Optimizar()` recibe el IR original y devuelve ambas listas más los cambios. El selector solo elige cuál de las dos versiones ya preparadas mostrar en Tres direcciones, Cuádruplos, Triplos y Código P.

**¿Qué reglas aplica?**

| Regla | Método | Ejemplo o criterio |
| --- | --- | --- |
| Propagación de constantes | `ValoresLocales.Reescribir()` → `Propagar()` | Sustituye `t1` por `12` si esa ubicación aún contiene la constante tipada. |
| Plegado | `EvaluadorConstanteIntermedio.Plegar()` | Evalúa aritmética `ENT`, comparaciones de enteros y lógica o igualdad de `VDD`/`FALS` cuando ambos valores están determinados (uno para `!`). |
| Identidad entera | `EvaluadorConstanteIntermedio.Identidad()` | `x + 0`, `x - 0`, `x * 1`, `x / 1`, `0 + x` y `1 * x` se convierten en copias. |
| Subexpresión común local | `ValoresLocales.Reescribir()` → `Version()` | Reutiliza una suma, resta, multiplicación o comparación de enteros con los mismos operandos en el mismo orden si su resultado sigue disponible. |
| Constantes globales y ramas inalcanzables | `ConstantesDeEntrada()` y `SimplificarSaltos()` | Cruza etiquetas y conserva en una unión solo las constantes que coinciden en todas las rutas alcanzables. Si la condición es constante, elimina el camino imposible. |
| Copia temporal sin uso | `FlujoOptimizacion.EliminarCopiasMuertas()` | Propaga hacia atrás la vivacidad de temporales entre bloques. Quita copias sin conversión cuyo valor no llega a ningún uso. |
| Mirilla | `MirillaIntermedia.RedirigirDelegadas()` y `SimplificarSaltos()` | Omite funciones intermediarias compatibles, simplifica saltos condicionales de valor conocido y elimina saltos a la etiqueta siguiente. |
| Invariante de ciclo | `InvariantesDeCiclo.Mover()` | Mueve a la entrada del ciclo un cálculo temporal cuyos operandos no cambian y que se puede evaluar incluso si el bucle no entra. |

**¿Cómo conserva el comportamiento?** Una reasignación cambia la versión de la ubicación. `LEER` invalida su destino y una llamada invalida las constantes de variables que podría modificar; los temporales del marco que llama no se modifican por ese efecto. Ejemplo: `5 / 2` se evalúa como `ENT` antes de una promoción a `DEC`. Si una operación entera constante desborda o divide por cero, el plegado se rechaza. `DEC`, potencia y `NUL` tampoco se evalúan en el optimizador. Una operación con efectos se conserva en las rutas donde puede ejecutarse.

**¿Qué se ahorra en el ejemplo inicial?** Los cuádruplos bajan de **3 a 2** y las instrucciones P de **10 a 4**. Las cargas `load` bajan de 5 a 2, los `store` de 2 a 1 y la altura máxima de la pila de evaluación de 2 a 1. Las operaciones de expresión pasan de 2 a 0 y los temporales distintos de 1 a 0. Son métricas estáticas. Mover un invariante puede dejar el mismo número de instrucciones en la tabla: si el cálculo se ejecutaba en cada vuelta, con tres vueltas pasa de tres evaluaciones a una. La altura de evaluación no incluye marcos ni profundidad de llamadas.

## 3. Para tomar las riendas del proyecto

### Recorrido: entradas, efectos y retornos

```text
Form1.EjecutarVerificacionTipos()
└── GeneradorCodigoIntermedio.Generar(verificador)
    └── Devuelve cuádruplos originales, árboles fuente y diagnósticos
        │
        ▼
Form1.MostrarCodigoIntermedio(resultado)
├── ConstructorRepresentaciones.Construir(original): valida las vistas originales
├── OptimizadorCodigoIntermedio.Optimizar(original)
│   ├── MirillaIntermedia.RedirigirDelegadas(): sustituye destinos de llamadas
│   ├── FlujoOptimizacion.ConstantesDeEntrada(): calcula hechos hasta punto fijo
│   ├── ValoresLocales.Reescribir(): aplica los hechos y las reglas dentro del bloque
│   ├── MirillaIntermedia.SimplificarSaltos(): cambia aristas y elimina código inalcanzable
│   │   └── Si cambia el flujo, se reconstruye el CFG y se repite la propagación
│   ├── FlujoOptimizacion.EliminarCopiasMuertas(): calcula vivacidad hacia atrás
│   ├── InvariantesDeCiclo.Mover(): reordena cálculos en la entrada de ciclos naturales
│   └── Devuelve original, optimizado y cambios en orden del IR
├── ConstructorRepresentaciones.Construir(optimizado): prepara las otras vistas
├── CalculadorCostoEjecucion.Calcular(): estima memoria y trabajo de ambas versiones
├── MostrarCostoEjecucion(tabla): llena el resumen comparativo
├── MostrarVersionIntermedio(): llena las vistas del selector
└── MostrarDetalleCostos(): llena el porcentaje por variable de la versión elegida
```

Al editar o volver a analizar, `LimpiarCodigoIntermedio()` invalida las versiones guardadas, vacía el resumen y el detalle de costos y desactiva el selector. Un diagnóstico de generación o conversión impide publicar la comparación.

### Invariantes que importan al cambiarlo

- **Identidad:** las variables se identifican por `Simbolo` y los temporales por el objeto creado por el generador. `FuncionContenedora` distingue `INI` y cada función por identidad, aunque se llamen igual. Los cuerpos intercalados no comparten hechos.
- **Orden:** se consultan las versiones de las fuentes antes de cambiar la versión del destino. `t1 = t1 * 4` lee el `t1` anterior. La pasada inversa quita la definición de vivos antes de sumar los usos de esa instrucción.
- **Cruces entre bloques:** el CFG parte del inicio de `INI` y de cada función como raíces independientes. El análisis hacia adelante intersecta constantes por tipo y valor; el análisis hacia atrás une usos de todos los sucesores. Así se puede conservar una captura dinámica usada después de una llamada.
- **Delegadas:** el patrón exige reenviar parámetros en orden y retornar el resultado sin conversiones; el destino debe tener el mismo padre léxico. No redirige cadenas cíclicas. Se eliminan únicamente los cuerpos intermediarios redirigidos.
- **Ciclos:** una arista que vuelve a un bloque que domina a su origen identifica un ciclo natural. Se requiere una entrada externa exclusiva a su cabecera y que los operandos estén definidos antes de entrar. Los candidatos son temporales de definición única con usos dominados por el cálculo original. Se mueven comparaciones `ENT` y operaciones enteras demostrablemente seguras (`x - x`, multiplicación por cero y divisiones por literales distintos de `0` y `-1`). Si hay llamadas dentro del ciclo, se descartan candidatos que lean variables.
- **Metadatos:** una reescritura conserva destino, tipo de resultado, posición, línea y función. Las dos versiones comparten los mismos árboles de expresión fuente; la comparación conserva el cambio final y las reglas que lo produjeron.

### Dónde tocar y cómo comprobarlo

| Archivo | Responsabilidad |
| --- | --- |
| [`OptimizadorCodigoIntermedio.cs`](../Automatas/OptimizadorCodigoIntermedio.cs) | Partición, reglas, evaluación tipada y reporte estructurado. |
| [`FlujoOptimizacion.cs`](../Automatas/FlujoOptimizacion.cs) | CFG, constantes globales, alcanzabilidad y vivacidad de temporales. |
| [`MirillaIntermedia.cs`](../Automatas/MirillaIntermedia.cs) | Delegadas, saltos y eliminación de instrucciones inalcanzables. |
| [`InvariantesDeCiclo.cs`](../Automatas/InvariantesDeCiclo.cs) | Dominadores, ciclos naturales y movimiento seguro a la entrada. |
| [`RepresentacionesIntermedias.cs`](../Automatas/RepresentacionesIntermedias.cs) | Construcción de vistas y métricas de cada versión. |
| [`CostoEjecucion.cs`](../Automatas/CostoEjecucion.cs) | Pesos P, bytes por símbolo, multiplicadores de ciclo y porcentajes. |
| [`Form1.cs`](../Automatas/Form1.cs) | Selector, costos, publicación y limpieza de ambas versiones. |
| [`PruebasOptimizacion.cs`](../tests/Automatas.Pruebas/PruebasOptimizacion.cs) | Equivalencia, cambios esperados, casos excluidos y métricas. |
| [`PruebasCostoEjecucion.cs`](../tests/Automatas.Pruebas/PruebasCostoEjecucion.cs) | Porcentajes por variable, ciclos constantes, anidamiento y datos inciertos. |

Ejecuta `dotnet run --project tests/Automatas.Pruebas/Automatas.Pruebas.csproj`. El oráculo de pruebas compara ambas versiones en casos de recursión, funciones anidadas, capturas, homónimos y ciclos. Consulta también el [contrato y plan de Unidad 3](plan-optimizacion.md).
