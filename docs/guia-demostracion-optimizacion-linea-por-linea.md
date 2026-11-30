# Guía de demostración: optimizaciones, ejemplos y recorrido línea por línea

Esta guía sirve para **pegar programas en SharpC delante de la maestra y abrir después el método que produjo cada cambio**. Mantiene tres perspectivas:

1. [Probar y explicar con ejemplos](#1-probar-y-explicar-con-ejemplos): programas completos, qué observar y qué decir.
2. [Defender el código línea por línea](#2-defender-el-código-línea-por-línea): entradas, llamadas, transformación y retornos.
3. [Tomar las riendas y depurar](#3-tomar-las-riendas-y-depurar): puntos de interrupción, variables y comprobaciones.

Las referencias `L38`, por ejemplo, significan **línea 38 del archivo C# indicado**, no del programa de demostración. Se explican las sentencias ejecutables; las llaves y líneas vacías solo delimitan bloques. Si cambia el archivo, usa también el nombre del método para localizarlo.

## 1. Probar y explicar con ejemplos

### Preparación común

1. Reemplaza el contenido del editor por **un solo ejemplo completo**, incluido `INI`.
2. Pulsa **Analizar y generar** en **Código intermedio**.
3. Observa **Original** y después **Optimizado** en Tres direcciones y Cuádruplos.
4. Abre **Costo de ejecución** para comparar memoria, trabajo estimado y porcentajes por variable.
5. Para explicar el ahorro, abre Código P y el resumen de costos.

SharpC genera representaciones; **no ejecuta `IMP` ni solicita datos para `LEER`**. Cuando se indica una salida, es el comportamiento que tendría el programa si se ejecutara. Los ejemplos con `LEER` sirven para que el optimizador trate ese dato como desconocido.

No se elige una optimización con el selector: todas se aplican al generar. El selector solo permite comparar las dos versiones guardadas. Por eso una demostración puede mostrar varias reglas encadenadas.

### E1. Plegado, propagación local y eliminación de copia temporal

```sharpc
INI {
    ENT vR = 2 + 3 * 4;
    IMP(vR);
}
```

| Original completo | Optimizado completo |
| --- | --- |
| `t1 = 3 * 4` | — |
| `vR = 2 + t1` | `vR = 14` |
| `IMP(vR)` | `IMP(vR)` |

**Busca:** `Plegado de constantes`, `Propagación de constantes` y `Copia temporal sin uso`.

**Qué decir:** «Primero se sustituye `3 * 4` por `12`; después el uso de `t1` por `12`; luego `2 + 12` por `14`. Al no quedar ningún uso del temporal, se elimina su copia. Son tres decisiones diferentes».

**Evidencia:** 3 → 2 cuádruplos y 10 → 4 instrucciones P. La salida sería `14`. `IMP(vR)` permanece: el reescritor no sustituye variables directamente en `IMP`, aunque sí puede sustituir temporales constantes.

**Abre:** `ValoresLocales.Reescribir`, `EvaluadorConstanteIntermedio.Plegar` y `FlujoOptimizacion.EliminarCopiasMuertas` en las secciones 2.4–2.7.

### E2. Identidades enteras con un valor desconocido

```sharpc
INI {
    FUNC ENT fIdentidad(ENT vX) {
        ENT vA = vX + 0;
        ENT vB = vA - 0;
        ENT vC = vB * 1;
        ENT vD = vC / 1;
        ENT vE = 0 + vD;
        ENT vF = 1 * vE;
        REGR vF;
    }
    IMP(fIdentidad(8));
}
```

**Busca:** seis registros de `Identidad entera`. Los cálculos se convierten en `vA = vX`, `vB = vA`, …, `vF = vE`. Las asignaciones a variables permanecen.

**Qué decir:** «No necesito conocer `vX` para saber que sumarle cero lo deja igual. El cuerpo de la función se analiza con un parámetro desconocido; no se especializa a partir del argumento `8`».

**Salida si se ejecutara:** `8`. **Abre:** `Identidad`, L251–259 del optimizador; su consumidor está en `Reescribir`, L139–142.

### E3. Subexpresión común local

```sharpc
INI {
    FUNC ENT fSuma(ENT vX, ENT vY) {
        ENT vA = vX + vY;
        ENT vB = vX + vY;
        REGR vB;
    }
    IMP(fSuma(2, 3));
}
```

**Antes:** hay dos sumas `vX + vY`. **Después:** queda `vA = vX + vY` y la segunda se convierte en `vB = vA`.

**Busca:** `Subexpresión común local`. **Salida si se ejecutara:** `5`.

**Qué decir:** «La primera suma registra las versiones de `vX`, `vY` y el lugar que guarda el resultado. La segunda puede reutilizarlo porque ninguna de esas ubicaciones cambió».

**Prueba de contraste:** inserta `vA = 30;` entre ambas sumas. Ya no debe reutilizar `vA`: dejó de guardar el primer resultado. También se invalida la coincidencia si se modifica `vX` o `vY`.

**Abre:** `Version`, L94–105; `Reescribir`, L144–170.

### E4. Propagación global al reunir dos caminos

```sharpc
INI {
    BOOL vCond;
    LEER(vCond);
    ENT vA = 4;
    SI(vCond) {
        vA = 10;
    }
    SINO {
        vA = 10;
    }
    IMP(vA + 1);
}
```

**Busca:** `Flujo global: propagación de constantes`, plegado y eliminación de la copia temporal. La versión optimizada conserva la decisión sobre `vCond`, pero el último cálculo acaba en `IMP(11)`.

**Qué decir:** «No sabemos qué rama se toma. Sí sabemos que ambas dejan `vA` en `10`. El punto de unión conserva ese hecho, y `vA + 1` se puede calcular antes de ejecutar el programa».

**Prueba de contraste:** cambia solamente el `10` del `SINO` por `20`. Debe permanecer el cálculo con `vA`, porque los caminos ya no coinciden. Las salidas posibles serían `11` o `21`.

**Abre:** constructor de `FlujoOptimizacion`, `ConstantesDeEntrada` y `Transferir`, sección 2.3.

### E5. Mirilla de condiciones, saltos y código inalcanzable

```sharpc
INI {
    SI(1 < 2) {
        IMP(7);
    }
    SINO {
        IMP(9);
    }
    SI(FALS) {
        IMP(99);
    }
    IMP(8);
}
```

**Busca:** `Mirilla: condición siempre verdadera`, `Mirilla: condición siempre falsa`, `Flujo global: código inalcanzable` y `Mirilla: salto a la etiqueta siguiente`.

**Qué observar:** se conservan las impresiones de `7` y `8`; se eliminan las de `9` y `99`. Pueden quedar etiquetas: la pasada no borra todas las etiquetas que ya no tienen referencias.

**Qué decir:** «Un salto por falso con condición verdadera nunca salta, así que se elimina. Con condición falsa siempre salta, así que se convierte en un salto incondicional. Se vuelve a recorrer el grafo para encontrar el código al que ya no se llega».

**Abre:** `SimplificarSaltos`, L75–101, y `Alcanzables`, L62–71.

### E6. Mirilla: quitar funciones intermediarias

```sharpc
INI {
    FUNC ENT fA(ENT vX) {
        REGR fB(vX);
    }
    FUNC ENT fB(ENT vY) {
        REGR fC(vY);
    }
    FUNC ENT fC(ENT vZ) {
        IMP(vZ);
        REGR vZ * 2;
    }
    IMP(fA(5));
}
```

**Antes:** la llamada sigue `INI → fA → fB → fC`. **Después:** la llamada de `INI` va directamente a `fC`; los cuerpos de `fA` y `fB` desaparecen del IR optimizado. La impresión dentro de `fC` permanece.

**Busca:** `Mirilla: llamada directa sin intermediaria` y `Mirilla: función delegada sin llamadas`. **Salida si se ejecutara:** `5`, después `10`.

**Qué decir:** «No copio el cuerpo de `fC` dentro de `INI`. Cambio el destino de la llamada y elimino los intermediarios que únicamente reenviaban argumentos y retornaban el resultado».

**Prueba de contraste:** agrega `IMP(vX);` antes del `REGR` en `fA`. `fA` debe permanecer porque ahora tiene un efecto propio. `fB` todavía puede desaparecer.

**Abre:** `MirillaIntermedia.RedirigirDelegadas`, L9–70.

### E7. Mover un invariante fuera del bucle

```sharpc
INI {
    FUNC VAC fPrueba(ENT vN, ENT vVueltas) {
        ENT vI = 0;
        MIENT(vI < vVueltas) {
            IMP(vN / 2);
            vI = vI + 1;
        }
    }
    fPrueba(9, 3);
}
```

**Busca:** `Ciclo: invariante movido antes de L…`. El número exacto de la etiqueta se consulta en el resultado.

**Qué observar:** el cuádruplo `t… = vN / 2` cambia de posición: pasa delante de la etiqueta a la que vuelve el salto del ciclo. `IMP(t…)` sigue dentro. La condición `vI < vVueltas` y el incremento de `vI` también siguen dentro.

**Qué decir:** «`vN` ya está definido como parámetro y no se modifica en el ciclo. Dividir un `ENT` entre `2` es seguro aunque el ciclo no entre. El temporal tiene una sola definición y sus usos están protegidos por esa definición».

**Salida si se ejecutara:** `4`, `4`, `4`, por división entera. Con tres vueltas, la división pasa de ejecutarse tres veces a una. El conteo estático puede quedar igual: se movió una instrucción, no se borró.

**Prueba de contraste:** cambia el segundo argumento a `0`. No se imprimiría nada. Cambiar el argumento de la llamada no especializa el cuerpo de la función.

**Abre:** `Mover`, `MoverUnaVez`, la función local `Estable` y `EsTotal`, sección 2.9.

### E8. Vivacidad global: una captura constante ya no se necesita

```sharpc
INI {
    ENT vA = 1;
    FUNC ENT fCambiar() {
        vA = 9;
        REGR 2;
    }
    ENT vR = vA + fCambiar();
    IMP(vR);
    IMP(vA);
}
```

**Original:** antes de llamar a `fCambiar`, se captura el valor anterior de `vA` en un temporal. La suma usa esa captura y el temporal retornado por la llamada.

**Optimizado:** la suma usa el literal `1` y el resultado de la llamada. La copia que capturaba `1` desaparece por `Copia temporal sin uso`. La llamada y `vA = 9` permanecen.

**Qué decir:** «La llamada puede cambiar la variable `vA`, pero no el temporal del marco que llama. La información constante del temporal cruza el bloque de la llamada. Cuando todos sus usos se sustituyen por `1`, la vivacidad permite eliminar su definición».

**Salida si se ejecutara:** `3`, después `9`. **Abre:** `Transferir`, L111–123, y las dos pasadas de `EliminarCopiasMuertas`, L126–159.

### E9. Mostrar por qué un cálculo NO debe salir del bucle

```sharpc
INI {
    FUNC VAC fRiesgo(ENT vN, ENT vD) {
        ENT vI = 0;
        MIENT(vI < vN) {
            IMP(vN / vD);
            vI = vI + 1;
        }
    }
    fRiesgo(0, 0);
}
```

**Qué observar:** `vN / vD` permanece dentro; no recibe la regla `Ciclo:`. No habría impresiones porque el ciclo da cero vueltas.

**Qué decir:** «Los operandos no cambian, pero eso no basta. El divisor es desconocido dentro de la función y podría ser cero. Adelantar la división introduciría un fallo en un programa que nunca necesitaba ejecutarla».

**Abre:** `EsTotal`, L118. Para que esta división se pueda adelantar, el divisor debe ser un literal entero distinto de `0` y `-1`; se excluye `-1` por el caso de desbordamiento del entero mínimo.

## 2. Defender el código línea por línea

### 2.1. Cómo llegan los datos: del botón al optimizador

Abre [`Form1.cs`](../Automatas/Form1.cs). Este es el orden real:

```text
btnGenerarCuadruplos_Click(sender, e)
└── btnEjecutar_Click(sender, e)
    ├── Tokenizador + AFD: llena tokensSintactico
    ├── EjecutarAnalisisSintactico(): llena erroresSintacticos
    └── EjecutarVerificacionTipos()
        ├── VerificadorTipos.Verificar(tokensSintactico)
        └── GeneradorCodigoIntermedio.Generar(verificador)
            │ devuelve ResultadoCodigoIntermedio
            ▼
        MostrarCodigoIntermedio(resultado)
        ├── ConstructorRepresentaciones.Construir(resultado)
        ├── OptimizadorCodigoIntermedio.Optimizar(resultado)
        │   └── devuelve ResultadoOptimizacion
        ├── ConstructorRepresentaciones.Construir(comparacion.Optimizado)
        ├── MostrarCostoEjecucion(tabla)
        ├── MostrarVersionIntermedio()
        └── MostrarDetalleCostos()
```

| Archivo y líneas | Qué recibe, hace y entrega |
| --- | --- |
| `Form1.cs`, L291–295 | El evento recibe el control que disparó el clic y sus argumentos. L293 ejecuta el análisis; L294 selecciona la pestaña. Devuelve `void`. |
| `Form1.cs`, L527 y L616–620 | `btnEjecutar_Click` analiza el texto del editor. L616 llama al sintáctico si no hubo errores léxicos; L620 llama a tipos si no hubo errores sintácticos. |
| `Form1.cs`, L139 | Crea `verificador`; todavía no hay cuádruplos. |
| `Form1.cs`, L140 | `Verificar(tokensSintactico)` consume los tokens con lexema y línea. Llena tipos, símbolos, ámbitos y errores dentro de `verificador`. |
| `Form1.cs`, L141–143 | Copia símbolos, funciones y diagnósticos a las colecciones del formulario. |
| `Form1.cs`, L144–145 | Solo si no hay errores semánticos llama a `Generar(verificador)`. El valor retornado pasa directamente como argumento a `MostrarCodigoIntermedio`. |
| [`GeneradorCodigoIntermedio.cs`](../Automatas/GeneradorCodigoIntermedio.cs), L9–22 | `Generar` recibe el análisis semántico. Verifica que sea válido y comprueba la estructura; ante errores devuelve un resultado sin instrucciones. |
| Generador, L23 | Construye `Sesion`, con contadores de temporales y etiquetas y las listas donde se acumulará el IR. |
| Generador, L26 | `sesion.Bloque(2, tokens.Count - 1, null)` recorre el cuerpo de `INI`. El `null` corresponde al destino de salida de un `ROMPER` del contenedor; aquí no hay uno. |
| Generador, L91–94 | Cada llamada a `Agregar` recibe operación, destino, fuentes, posición y tipo. L94 agrega un `Cuadruplo` a `Instrucciones`; no retorna un cálculo ejecutado. |
| Generador, L27 | Devuelve `ResultadoCodigoIntermedio` con instrucciones, errores y expresiones fuente. Su receptor inmediato es `MostrarCodigoIntermedio`. |
| `Form1.cs`, L172 | Limpia los resultados anteriores. |
| `Form1.cs`, L173–174 | Prepara las representaciones originales y detiene la publicación si hay errores. |
| `Form1.cs`, L175 | **Entrada exacta del optimizador:** recibe el `resultado` con los cuádruplos originales, no texto del editor. Guarda el retorno en `comparacion`. |
| `Form1.cs`, L176–177 | Convierte los cuádruplos optimizados en las representaciones visuales; verifica diagnósticos. |
| `Form1.cs`, L179–181 | Guarda las dos versiones y sus vistas en campos del formulario. |
| `Form1.cs`, `MostrarCodigoIntermedio` | Habilita el selector, calcula y muestra los costos, y muestra la versión elegida. Devuelve `void`; su efecto está en los campos y controles. |

#### Los objetos que viajan entre métodos

En [`Cuadruplo.cs`](../Automatas/Cuadruplo.cs), L31–42, se construye una instrucción. Para `vR = 2 + t1`:

| Propiedad | Valor del ejemplo |
| --- | --- |
| `Destino` | Operando de la variable `vR`; conserva su objeto `Simbolo`. |
| `Fuente1` | Literal `2`, de tipo `ENT`. |
| `Fuente2` | Operando temporal `t1`, de tipo `ENT`. |
| `Operacion` | `+`. |
| `TipoResultado` | `ENT`: tipo del cálculo antes de convertir al destino. |
| `PosicionToken`, `Linea` | Lugar de origen de la operación. |
| `FuncionContenedora` | `null` para `INI`, o el símbolo de la función. |

Las propiedades del cuádruplo son de solo lectura. El optimizador crea otro cuádruplo para reemplazarlo. `ResultadoCodigoIntermedio`, L57–67, ofrece listas de solo lectura con `Instrucciones`, `Errores` y `Expresiones`.

### 2.2. El coordinador: `Optimizar`

Abre [`OptimizadorCodigoIntermedio.cs`](../Automatas/OptimizadorCodigoIntermedio.cs).

**Recibe:** `ResultadoCodigoIntermedio original`, desde `Form1.MostrarCodigoIntermedio`, L175.

**Devuelve:** `ResultadoOptimizacion` con `Original`, `Optimizado` y `Cambios`, al campo local `comparacion` de ese método. No cambia el texto fuente ni la lista original.

| Línea | Sentencia y explicación |
| --- | --- |
| L40 | `var cambios = ...`: crea el futuro reporte. |
| L41 | Si la generación tiene errores, retorna ambas referencias apuntando al original y un reporte vacío. |
| L43 | Envuelve cada cuádruplo en un `CambioOptimizacion`. Al principio `Antes` y `Despues` apuntan al mismo cuádruplo. |
| L44 | Copia la lista de envoltorios para recordar el orden original del reporte. Los objetos `CambioOptimizacion` siguen siendo compartidos. |
| L45 | Llama a `RedirigirDelegadas(codigo)` antes de reescribir capturas y argumentos, porque el reconocimiento de delegadas espera ese patrón del generador. |
| L46 | Declara el indicador de cambios en el flujo. |
| L47–49 | Inicia la repetición y construye un CFG con las instrucciones que aún existen. |
| L50 | `ConstantesDeEntrada()` entrega pares: bloque → constantes conocidas al entrar. El análisis termina antes de recorrer el resultado. |
| L52 | Crea un `ValoresLocales` independiente con `par.Value` y reescribe la lista de instrucciones `par.Key.Codigo`. |
| L54 | `SimplificarSaltos(codigo)` puede quitar aristas o instrucciones. Guarda su retorno booleano. |
| L55 | Si cambió el flujo, reconstruye el CFG y vuelve a calcular hechos; no reutiliza aristas obsoletas. |
| L56 | Construye el CFG actual y ejecuta vivacidad global para eliminar copias temporales sin uso. |
| L57 | Mueve invariantes sobre la lista compartida `codigo`. |
| L58 | Filtra `Despues == null`, extrae los cuádruplos restantes y respeta el nuevo orden de la lista. |
| L59 | Selecciona los envoltorios con reglas desde `ordenOriginal`: el reporte conserva el orden de origen aunque se hayan movido instrucciones. |
| L60–61 | Construye el IR optimizado. Copia la lista de expresiones fuente; no reconstruye sus árboles a partir del IR simplificado. |
| L62 | Empaqueta las dos versiones y el reporte; retorna a `Form1`. |

#### Cómo un método `void` entrega cambios

En el mismo archivo:

| Líneas | Efecto |
| --- | --- |
| L10 | El constructor de `CambioOptimizacion` inicializa `Antes = Despues = antes`. |
| L11–13 | `Antes` no se reasigna; `Despues` es reemplazable; `Reglas` acumula explicaciones. |
| L15–19 | `Reescribir` recibe operación, destino, fuentes y nombre de regla. Crea un nuevo `Despues`, conserva metadatos y agrega la regla. Retorna `void`. |
| L22 | `Eliminar` pone `Despues = null` y registra el motivo. No borra `Antes`. |
| L27–33 | El constructor de `ResultadoOptimizacion` guarda las dos versiones y expone la lista de cambios como solo lectura. |

**Respuesta para la maestra:** «`void` no significa que no haga nada: estas pasadas modifican los objetos de una lista que comparten con el coordinador. El resultado final se materializa en L58–62».

### 2.3. Cómo se construye el CFG y se propagan constantes globales

Abre [`FlujoOptimizacion.cs`](../Automatas/FlujoOptimizacion.cs). Un CFG es el grafo de los caminos por los que puede continuar el programa. Sus bloques pueden ser más pequeños que un bloque básico máximo: aquí también se corta después de servicios, lecturas e impresiones.

#### Constructor `FlujoOptimizacion(codigo)`, L21–52

**Recibe:** los envoltorios actuales desde el coordinador o desde otra pasada. **Entrega:** una nueva instancia con `Bloques`, sucesores y predecesores; no retorna una lista de cuádruplos nuevos.

| Línea | Qué hace |
| --- | --- |
| L23 | Comienza sin bloque abierto. |
| L24 | Prepara el mapa `(función, nombre de etiqueta) → bloque`. La función es su símbolo, no su nombre textual. |
| L25 | Marca que todavía falta identificar la raíz de `INI`. |
| L26–29 | Recorre los cambios y omite los que tienen `Despues == null`. |
| L30–31 | Abre bloque al empezar, cambiar de función o llegar a etiqueta/entrada de función. |
| L33–34 | Marca como raíz el comienzo de cada función y el primer bloque de `INI`. |
| L35 | Guarda cuál es el siguiente bloque en el orden físico del IR. Todavía no es necesariamente un sucesor ejecutable. |
| L36 | Agrega el bloque al grafo. |
| L38 | Una vez encontrado código de `INI`, deja de buscar su raíz. |
| L39 | Agrega el envoltorio al bloque: es el mismo objeto que ve `Optimizar`. |
| L40 | Registra el destino de cada etiqueta. |
| L41–42 | Cierra el bloque después de una operación que no sea cálculo, etiqueta, argumento o parámetro. Los siguientes datos globales se transferirán mediante aristas. |
| L44–46 | Recorre los bloques ya construidos y examina su última instrucción. |
| L47–48 | Si termina en salto, enlaza el destino de la etiqueta dentro de la misma función. |
| L49–51 | Agrega caída al bloque siguiente solo si no termina en salto incondicional/retorno/fin y el siguiente pertenece al mismo marco y no es una entrada de función. |
| L55–56 | `Enlazar(a,b)` agrega `b` a `a.Salidas` y `a` a `b.Entradas`. Devuelve `void`; modifica ambos bloques. |
| L58 | `EsSalto(q)` devuelve si la operación es `SALTO` o `SALTO_FALSO`. |
| L59–60 | `Ubicacion(o)` devuelve el `Simbolo` de una variable, el objeto operando de un temporal o `null` para un literal/etiqueta. Esto evita mezclar variables homónimas. |

En E4 el flujo relevante es:

```text
             ifFalse vCond
              │         │
              ▼         ▼
          vA = 10    vA = 10
              │         │
              └────┬────┘
                   ▼
             t1 = vA + 1
                   │
                   ▼
                IMP(t1)
```

#### `ConstantesDeEntrada()`, L74–99

**Recibe:** ningún parámetro; usa `Bloques` de su instancia. **Devuelve:** `Dictionary<BloqueOptimizacion, Dictionary<object, OperandoIntermedio>>`. Lo consume `Optimizar`, L50–52, para inicializar cada reescritor local.

| Línea | Qué hace |
| --- | --- |
| L76 | Crea el mapa de hechos a la entrada de cada bloque. |
| L77 | Crea el mapa de hechos a la salida. |
| L78 | Encola las raíces: `INI` y funciones. Cada raíz comienza sin asumir valores del llamador. |
| L79 | `enCola` evita encolar repetidamente el mismo bloque pendiente. |
| L80–82 | Saca un bloque y lo quita del conjunto de pendientes. |
| L83 | Inicializa vacía su entrada. |
| L84 | Si es una raíz, no hereda constantes; si no, examina predecesores. |
| L86 | Reúne las salidas de predecesores que ya han sido procesados. Cuando otros produzcan o cambien hechos, este bloque se vuelve a encolar. |
| L87 | Toma candidatos de la primera salida disponible. |
| L88–89 | Solo conserva un candidato si todos esos predecesores contienen la misma ubicación con el mismo tipo y texto literal. |
| L91 | Guarda el mapa de entrada del bloque. |
| L92 | Copia la entrada a un `estado` de trabajo para recorrer las instrucciones. |
| L93 | Invoca `Transferir` por cada instrucción. Esta etapa calcula hechos, no reescribe el IR. |
| L94–95 | Si la salida no cambió respecto de la anterior, no vuelve a propagarla. |
| L96 | Guarda la nueva salida. |
| L97 | Encola sucesores porque sus entradas podrían cambiar. |
| L99 | Con la cola vacía devuelve los hechos estabilizados: se alcanzó un punto fijo. |
| L102 | `Igual(a,b)` compara tipo y texto literal. No compara los objetos literal por referencia. |

**Traza de E4:** salida de rama verdadera `{vA → ENT 10}`; salida de rama falsa `{vA → ENT 10}`; entrada de la unión `{vA → ENT 10}`. Si una rama entrega `20`, esa ubicación no pasa la condición de L88.

#### `Transferir(q, estado)`, L104–123

**Recibe:** una instrucción y el mapa mutable de constantes de ese punto. **Devuelve:** `void`; modifica `estado`, que `ConstantesDeEntrada` usará como salida del bloque.

| Línea | Qué hace |
| --- | --- |
| L106–109 | La función local `Valor(o)` consulta la ubicación. Devuelve su literal conocido o el operando original si no se conoce. Se usa únicamente durante esta transferencia. |
| L112–113 | Ante `LLAMAR`, elimina del estado todas las claves de tipo `Simbolo`: la llamada puede modificar variables. Mantiene las claves de temporales del marco que llama. |
| L114–115 | Obtiene la ubicación de destino; si no existe, esta instrucción no define una ubicación y termina. |
| L116–117 | Resuelve las fuentes con el estado anterior a la escritura. |
| L118 | Para `=`, la constante candidata es la primera fuente. |
| L119–120 | Para otro cálculo intenta plegarlo y recibe el literal mediante `out constante`. |
| L121 | Invalida el valor anterior del destino, también para parámetros, lecturas y resultados desconocidos. |
| L122–123 | Registra una nueva constante solo si fuente, resultado y destino son del mismo tipo y el literal está admitido por el evaluador. |

**Punto importante de E8:** la llamada pierde el hecho sobre la variable `vA`, pero conserva el hecho sobre la captura temporal `t1 = 1`. No propaga el valor global nuevo de la función: analiza cada raíz por separado.

### 2.4. Reescritura local: sustituir fuentes y elegir una regla

Archivo: [`OptimizadorCodigoIntermedio.cs`](../Automatas/OptimizadorCodigoIntermedio.cs).

#### Estado y auxiliares de `ValoresLocales`

| Líneas | Qué reciben y qué producen |
| --- | --- |
| L78–84 | `siguiente` numera versiones; `versiones` guarda la versión actual de cada ubicación; `constantes` guarda valores; `deEntrada` identifica hechos heredados; `literales` da identificadores a constantes; `expresiones` recuerda resultados reutilizables. |
| L86–89 | El constructor recibe el mapa de entrada calculado por el CFG. Copia los hechos a `constantes` y sus claves a `deEntrada`, para distinguir en el reporte propagación global y local. |
| L92 | `Ubicacion(o)` delega en el helper del CFG. |
| L96 | `Version(null)` retorna `0`, reservado para ausencia de operando. |
| L97–101 | Si hay una ubicación, le asigna una versión si todavía no tiene y devuelve su identificador. |
| L103–105 | Para un literal usa `(tipo,texto)` como clave; asigna o recupera un identificador. |
| L108–112 | `Propagar(o, variables)` recibe un operando y el permiso de sustituir variables. Devuelve el literal conocido si se permite y existe; si no, retorna `o`. El permiso no restringe los temporales. |

#### `Reescribir(bloque)`, L115–170

**Recibe:** `List<CambioOptimizacion>` de un bloque alcanzable. Se llama en `Optimizar`, L52, con un reescritor recién creado. **Devuelve:** `void`; sustituye `cambio.Despues` y agrega reglas en objetos compartidos.

| Línea | Acción concreta |
| --- | --- |
| L117–119 | Recorre cada envoltorio y toma su instrucción actual, no necesariamente el cuádruplo original. |
| L120 | `EsCalculo` distingue asignaciones y operadores de control/servicios. Su `switch`, L65–72, devuelve un booleano. |
| L121–123 | Decide si las fuentes son valores sustituibles; no trata el nombre de una función llamada como si fuera una variable con valor constante. |
| L124 | Permite sustituir variables en cálculos y en condiciones de salto. |
| L125 | Consulta `Propagar` para la primera fuente y guarda el resultado en `a`. |
| L126 | Hace lo mismo con la segunda fuente y guarda en `b`. |
| L127 | Conserva la operación inicial en `op`. |
| L128–131 | Si cambió alguna fuente, registra propagación. Si la ubicación estaba en `deEntrada`, la etiqueta dice `Flujo global:`. |
| L133 | Inicializa vacía la posible clave de una subexpresión común. |
| L134 | Si es un cálculo distinto de `=`, llama a `Plegar(tipo,op,a,b,out valor)`. |
| L136 | Si el plegado respondió `true`, cambia a una asignación del literal: `op = "="; a = valor; b = null`. |
| L137 | Registra `Plegado de constantes`. |
| L139 | Si no se pudo plegar, intenta `Identidad`. |
| L141–142 | Si hay identidad, convierte a copia del operando devuelto y registra `Identidad entera`. |
| L144–147 | Si ninguna regla anterior aplicó, limita subexpresiones comunes a sumas/restas/productos de enteros y comparaciones enteras, con destino del mismo tipo que el resultado. |
| L150 | Construye la clave `(operación, versión de a, versión de b)`. El orden de operandos importa. |
| L151 | Busca una expresión igual y verifica que la ubicación que guardaba su resultado conserve su versión. |
| L153–154 | Reemplaza el nuevo cálculo por copia del resultado disponible y registra `Subexpresión común local`. |
| L158 | Comprueba si realmente cambiaron operación o fuentes. |
| L159–160 | Crea el nuevo cuádruplo con las fuentes elegidas y conserva destino, tipo, posición, línea y función. |
| L162 | Si no define un resultado de cálculo/parámetro, pasa a la siguiente instrucción. Los servicios y llamadas cierran el bloque; sus efectos globales se modelan en `Transferir`. |
| L163–164 | Localiza el destino; si no hay ubicación, no registra hechos sobre él. |
| L165 | Incrementa la versión del destino porque acaba de escribirse. |
| L166–167 | Elimina su constante y su condición de hecho heredado anteriores. |
| L168–169 | Si quedó una asignación de literal válido sin cambio de tipo, registra la nueva constante del destino. |
| L170 | Si se analizó una subexpresión común, registra dónde quedó su resultado y la versión de ese destino. |

#### Traza de E1, antes de eliminar copias

| Instrucción que entra | Estado anterior | Decisión de `Reescribir` | Estado posterior |
| --- | --- | --- | --- |
| `t1 = 3 * 4` | Sin constantes | `Plegar` devuelve `true`, `valor = Literal("12","ENT")`; crea `t1 = 12`. | `t1 → 12`. |
| `vR = 2 + t1` | `t1 → 12` | `Propagar(t1,true)` devuelve `12`; `Plegar` devuelve `14`; crea `vR = 14`. | `t1 → 12`, `vR → 14`. |
| `IMP(vR)` | Ambas constantes conocidas | `propagarVariables` es falso para `IMP`; conserva la variable. | No define un resultado. |

Después de esta pasada hay **todavía tres cuádruplos**. La tercera regla, vivacidad, es la que quita `t1 = 12`.

### 2.5. Evaluación tipada e identidades: el `bool` y el `out`

Archivo: [`OptimizadorCodigoIntermedio.cs`](../Automatas/OptimizadorCodigoIntermedio.cs).

`Plegar` devuelve **dos cosas distintas**: su retorno `bool` indica si pudo demostrar el resultado; el parámetro `out valor` entrega el operando literal. Lo llaman tanto el análisis global (`Transferir`) como la reescritura (`ValoresLocales.Reescribir`). El primero registra hechos; el segundo crea una instrucción nueva.

| Líneas | Explicación de cada sentencia relevante |
| --- | --- |
| L178–182 | `Entero(o,out valor)` inicializa `valor = 0`, exige literal `ENT` sin símbolo ni marca temporal e intenta convertirlo a `int` con cultura invariante. Devuelve si tuvo éxito. |
| L185–188 | `Booleano` establece el valor según `VDD` y acepta únicamente literales `VDD`/`FALS` de tipo `BOOL`. `NUL` no pasa esta comprobación. |
| L191 | `EsConstante` acepta los literales reconocidos por esos dos métodos. |
| L192–193 | `EsEnteroSeguro` acepta operandos enteros de variables/temporales o literales válidos. No demuestra por sí solo que cualquier operación con ellos sea segura. |
| L194 | `Bool(b)` construye el operando SharpC `VDD` o `FALS` y lo retorna al evaluador. |
| L196–197 | `EsComparacion(op)` identifica las seis comparaciones admitidas. |
| L202 | `Plegar` empieza con `valor = null`: todavía no hay resultado demostrado. |
| L203 | Si el resultado es booleano y la primera fuente es booleano literal, entra al caso lógico. |
| L205 | Para `!` con una fuente, calcula `!p`. |
| L206–212 | Con dos booleanos literales, selecciona `&&`, `\|\|`, `==` o `<>` y llama a `Bool` con el resultado. No elimina las instrucciones que evaluaron llamadas previas. |
| L214 | Devuelve si se construyó el literal booleano. |
| L216 | Si no era el caso anterior, exige dos literales enteros; si falta alguno retorna `false`. |
| L217–226 | Si el resultado es `BOOL`, selecciona la comparación entre `x` e `y` y construye su literal. |
| L228 | Devuelve si la comparación era reconocida. |
| L230 | Si no es comparación ni resultado `ENT`, rechaza el plegado. |
| L233 | Declara el entero donde se almacenará el resultado. |
| L234 | `checked` exige detectar el desbordamiento al calcular. |
| L236–242 | Selecciona suma, resta, multiplicación o división con divisor distinto de cero. Cualquier otra operación retorna `false`; por ejemplo, potencia. |
| L245 | Construye el literal con el entero calculado y formato independiente de la cultura. |
| L246 | Devuelve `true` al llamador, que ya puede usar `valor`. |
| L248 | Si hubo `OverflowException`, devuelve `false`: el cálculo permanece en el IR. |
| L254 | `Identidad` comienza con resultado desconocido. |
| L255 | Exige resultado y dos operandos `ENT`. |
| L256–257 | Si el derecho es `0` en `+/-`, o `1` en `*/`, el resultado elegido es la fuente izquierda. |
| L258 | Si el izquierdo es `0` en suma o `1` en producto, el resultado es la fuente derecha. |
| L259 | Devuelve si el operando elegido es un entero admisible. `out valor` contiene ese operando, no un literal calculado nuevo. |

**Distinción para E2:** `Plegar("ENT","+",vX,0,...)` retorna `false` porque `vX` es desconocido; `Identidad` retorna `true` y entrega `vX`. No se ejecuta la función para descubrir el valor.

### 2.6. Subexpresiones comunes: por qué no se reutiliza un valor viejo

Usa E3 y vuelve a `Reescribir`, L150–170.

Traza ilustrativa de los identificadores internos (son versiones del optimizador, no valores de ejecución):

1. El parámetro `vX` recibe versión 1 y `vY` versión 2.
2. `vA = vX + vY` forma la clave `("+",1,2)`.
3. No existe esa clave, así que conserva la suma. Escribe `vA`, versión 3.
4. Guarda `expresiones[("+",1,2)] = (vA,3)`.
5. `vB = vX + vY` vuelve a formar `("+",1,2)`.
6. Comprueba `Version(vA) == 3`; se cumple. Crea `vB = vA`.
7. Actualiza la versión de `vB` y registra que ahora también guarda ese resultado.

Si insertas `vA = 30`, su versión cambia: la comparación de L151 falla. Si insertas `vX = 6`, cambia la clave de las fuentes. El nombre textual de la expresión no es suficiente para reutilizarla.

### 2.7. Eliminación de copias: vivacidad hacia atrás hasta punto fijo

Abre [`FlujoOptimizacion.cs`](../Automatas/FlujoOptimizacion.cs), L126–159. Aplica a E1 y E8.

**Recibe:** ningún argumento público; usa el CFG reconstruido tras simplificar saltos. **Devuelve:** `void`; marca `Despues = null` en las copias eliminadas. El coordinador las excluye de la salida en L58 del optimizador.

Una ubicación está **viva** si su valor actual puede leerse antes de sobrescribirse. Esta pasada calcula vivacidad de **temporales**, no elimina asignaciones a variables del usuario.

| Línea | Qué hace |
| --- | --- |
| L128 | Inicializa el conjunto de temporales vivos a la entrada de cada bloque. |
| L129–130 | La función local `VivosSalida(b)` retorna la unión de los vivos de entrada de todos sus sucesores. Si cualquiera los necesita, hay que conservarlos. |
| L131–132 | Prepara una cola en orden inverso y un conjunto para evitar duplicados. |
| L133–135 | Saca un bloque pendiente. |
| L136 | Calcula sus vivos de salida según los hechos actuales. |
| L137 | `RecorrerInverso(b,vivos,false)` calcula qué debe estar vivo al entrar. Con `false` no modifica todavía el código. |
| L138 | Si el conjunto no cambió, no propaga más trabajo. |
| L139 | Guarda la entrada actualizada. |
| L140 | Encola predecesores: sus salidas dependen de esta entrada. |
| L142 | Cuando termina el punto fijo, repite el recorrido con `aplicar = true` para borrar usando los hechos completos. |
| L147 | `RecorrerInverso` recorre el bloque desde su última instrucción. |
| L149–150 | Obtiene el envoltorio y el cuádruplo actual. |
| L151 | Comprueba que el destino sea temporal y retira su definición de los vivos. Si `Remove` devuelve `false`, ese valor no era necesario después. Exige además que sea una copia `=`. |
| L152–153 | Exige igualdad de tipos y una fuente de ubicación o literal aceptado; así no borra una conversión ni una operación potencialmente fallida. |
| L155 | Solo en la pasada definitiva marca la eliminación y agrega `Copia temporal sin uso`. |
| L156 | No añade como uso la fuente de una copia que se eliminaría. Esto permite eliminar cadenas de copias muertas. |
| L158 | Si la instrucción permanece y lee un temporal en la primera fuente, lo agrega a vivos. |
| L159 | Hace lo mismo para la segunda fuente. |

**Traza de E1:** hacia atrás se encuentra `IMP(vR)` (no usa temporales), `vR = 14` (tampoco) y `t1 = 12`. Como `t1` no estaba vivo y es copia sin conversión, se elimina.

**Traza de E8:** al reemplazar el uso de la captura por `1`, el temporal deja de estar vivo en los bloques posteriores a la llamada. El punto fijo transmite ese hecho al bloque anterior y permite borrar la copia original. Una captura desconocida que aún se leyera permanecería.

### 2.8. Mirilla de funciones, condiciones y saltos

Abre [`MirillaIntermedia.cs`](../Automatas/MirillaIntermedia.cs).

#### `RedirigirDelegadas(codigo)`, L9–70

**Cuándo:** primera pasada de `Optimizar`, L45. **Recibe:** lista de envoltorios recién creados. **Devuelve:** `void`, modificando destinos de llamadas y marcando cuerpos eliminados.

| Línea | Qué hace |
| --- | --- |
| L11–12 | Indexa las entradas `FUNCION` por identidad de símbolo y posición en la lista. |
| L13–14 | La función local `Parametros(inicio)` devuelve los `PARAMETRO` consecutivos después de esa entrada y del mismo contenedor. |
| L16 | Prepara candidatos: símbolo de delegada → destino de su llamada y posición del fin de cuerpo. |
| L17–20 | Recorre funciones, obtiene posición y parámetros. |
| L21–22 | Extrae el cuerpo hasta salir de esa función o encontrar `FIN_FUNCION`. |
| L23 | Calcula el índice donde debería estar el fin. |
| L24–25 | Descarta si no termina en el `FIN_FUNCION` esperado; evita tratar un cuerpo anidado como delegación simple. |
| L27 | Guarda el número de parámetros `n`. |
| L28 | Exige el tamaño del patrón: `n` capturas, `n` argumentos, una llamada y un retorno. Para `VAC` tolera el retorno implícito adicional del generador. |
| L29 | Toma la instrucción situada después de las capturas y argumentos: debe ser la llamada. |
| L30 | Exige `LLAMAR` y una función destino con cuerpo conocido. |
| L31 | Exige el mismo padre léxico. Eliminar un marco no debe cambiar dónde se encuentran las variables capturadas. |
| L32 | Exige mismo tipo de retorno y aridad `n`. |
| L33–34 | Obtiene parámetros del destino y comprueba la misma cantidad. |
| L35–40 | Recorre los pares parámetro/captura/argumento y comienza suponiendo un reenvío exacto. |
| L41–42 | Cada copia debe capturar el parámetro correspondiente en un temporal sin conversión. |
| L43–44 | Cada argumento debe usar esa captura, ocupar la posición `p` y coincidir con el tipo del parámetro destino. Si falla, marca `exacta = false` y sale del ciclo. |
| L46–47 | Después de la llamada solo puede haber retornos de su mismo resultado. Para funciones con valor, la llamada debe haber definido un temporal. |
| L48 | Registra la función como candidata delegada. |
| L51 | Crea el mapa de redirecciones definitivas. |
| L52–55 | Por cada candidata comienza desde su destino y recuerda los símbolos visitados. |
| L56–57 | Sigue la cadena de delegadas sin repetir símbolos. |
| L58 | Solo registra si llega a una función final no delegada. Una cadena cíclica no se redirige. |
| L60–62 | Recorre las instrucciones originales para ajustar llamadas. |
| L63–64 | Selecciona llamadas a delegadas desde código que permanecerá; omite llamadas dentro de cuerpos intermediarios que se van a borrar. |
| L65 | Reescribe `Fuente1` con la función final, conserva destino de retorno y aridad, y agrega la regla. |
| L68–70 | Marca eliminadas todas las instrucciones de cada cuerpo intermediario redirigido, desde `FUNCION` hasta `FIN_FUNCION`. |
| L73 | `Numero(n)` convierte índices/aridades a texto con cultura invariante para comparar el patrón. |

**Traza de E6:** `delegadas = { fA → fB, fB → fC }`; `directos = { fA → fC, fB → fC }`. Cambia la llamada externa a `fA` por `fC`. `fC` no es delegada porque tiene impresión y multiplicación propias. La función no se integra en línea: sigue existiendo una instrucción `LLAMAR`.

#### `SimplificarSaltos(codigo)`, L75–101

**Cuándo:** después de cada reescritura local/global. **Recibe:** lista actual de envoltorios. **Devuelve:** `bool cambio` a `Optimizar`, L54. Si es verdadero, se repite el análisis global.

| Línea | Qué hace |
| --- | --- |
| L77 | Inicializa `cambio = false`. |
| L78 | Forma una lista de envoltorios activos. |
| L79–81 | Recorre sus instrucciones. |
| L82 | Solo procesa `SALTO_FALSO` cuya fuente es un booleano literal admitido. |
| L83 | Si es verdadero, elimina el salto: su condición de salto nunca se cumple. |
| L84 | Si es falso, reemplaza por `SALTO` sin fuentes de condición: siempre se toma. |
| L85 | Marca que cambió el flujo. |
| L87 | Reconstruye el CFG después de cambiar los saltos. |
| L88 | Obtiene los bloques alcanzables desde sus raíces. |
| L89–91 | En bloques no alcanzables, elimina las instrucciones salvo etiquetas y `FIN_FUNCION`, y registra la regla global. |
| L92 | Actualiza la lista activa después de las eliminaciones. |
| L93–96 | Recorre pares consecutivos de instrucciones. |
| L97–98 | Comprueba salto incondicional a la etiqueta inmediatamente siguiente, del mismo marco. |
| L99 | Elimina ese salto porque caer al siguiente punto tiene el mismo efecto. |
| L101 | Devuelve si hubo alguna modificación. |

#### `Alcanzables()`, en `FlujoOptimizacion.cs`, L62–71

| Línea | Acción y retorno |
| --- | --- |
| L64 | Crea un conjunto de bloques visitados. |
| L65 | Encola todas las raíces. Las funciones se consideran entradas independientes; esto no es un análisis general de funciones nunca llamadas. |
| L66–68 | Mientras haya pendientes, extrae uno. |
| L69 | Si era nuevo, encola sus sucesores. El conjunto evita ciclos infinitos. |
| L71 | Devuelve el conjunto a la mirilla o al análisis de ciclos. |

### 2.9. Invariantes: detectar el ciclo y mover una instrucción

Abre [`InvariantesDeCiclo.cs`](../Automatas/InvariantesDeCiclo.cs).

**Cuándo:** `Optimizar`, L57, después de simplificar el flujo y eliminar copias. **Recibe:** la lista actual de envoltorios. **Devuelve:** `Mover` es `void`; cambia físicamente el orden de `codigo`. Su auxiliar `MoverUnaVez` devuelve `true` si movió algo y requiere reconstruir el grafo.

Un bloque **domina** a otro si todo camino desde la entrada hasta el segundo pasa por el primero. La **cabecera** es el punto al que vuelve el ciclo. El **preencabezado** es una entrada previa que no se recorre en cada vuelta. Esta implementación aprovecha una entrada exclusiva existente; no crea etiquetas nuevas para cualquier ciclo arbitrario.

#### Dominadores y ciclos naturales

| Línea | Qué hace |
| --- | --- |
| L10 | `Mover` repite `MoverUnaVez(codigo)` mientras responda verdadero. |
| L15 | `MoverUnaVez` construye el CFG de la lista actual. |
| L16 | Obtiene sus bloques alcanzables. |
| L17 | Numera las posiciones de bloques en la lista física. |
| L18 | Si no hay ninguna arista hacia una posición anterior o igual, no hay ciclo que estudiar y devuelve `false`. |
| L19–21 | Inicializa dominadores: cada raíz se domina a sí misma; otros bloques comienzan con todos los alcanzables de su función como candidatos. |
| L23–25 | Inicia el punto fijo y limpia la bandera de cambios. |
| L26 | Recorre bloques que no son raíces. |
| L28 | Toma sus predecesores alcanzables. |
| L29 | Copia los dominadores del primer predecesor. |
| L30 | Intersecta con los de los restantes: un dominador debe aparecer en todos los caminos. |
| L31 | Agrega el propio bloque. |
| L32 | Si cambió su conjunto, lo actualiza y marca trabajo pendiente. |
| L34 | Repite hasta que ningún conjunto cambia. |
| L36 | Prepara el mapa cabecera → conjunto de bloques del ciclo. |
| L37–38 | Busca aristas cuyo destino domina a su origen; son las aristas de retorno de ciclos naturales. |
| L40–41 | Crea el conjunto del ciclo incluyendo la cabecera; si ya existe, une otros retornos hacia ella. |
| L42–43 | Inicia una pila de recorrido inverso desde el origen del retorno. |
| L44–47 | Añade bloques y sus predecesores hasta encontrar los ya visitados. La cabecera ya incluida detiene la expansión por ese punto. |

#### Elegir entrada, operandos y usos seguros

| Línea | Qué hace |
| --- | --- |
| L51 | Procesa primero los ciclos con menos bloques. |
| L53–54 | Obtiene cabecera y cuerpo del ciclo. |
| L55 | Exige cabecera con etiqueta y que no sea una raíz sin entrada anterior. |
| L56 | Reúne predecesores de cabecera que están fuera del ciclo. |
| L57 | Exige exactamente uno, alcanzable. |
| L58–59 | Toma ese bloque previo y pregunta si termina en salto incondicional. |
| L60–61 | Exige que el previo solo conduzca a la cabecera, por salto o caída directa sin condición. Así no adelanta el cálculo sobre un camino ajeno al ciclo. |
| L63–64 | Reúne las instrucciones de la misma función junto con sus bloques y envoltorios. |
| L65–66 | Indexa todas las definiciones por ubicación. |
| L67–68 | Indexa todos los usos de temporales en fuentes. |
| L69 | Detecta si el cuerpo tiene llamadas: podrían modificar variables visibles. |
| L70 | Prepara el conjunto de instrucciones ya movidas en esta ronda. |
| L71 | Elige el objeto delante del cual insertará: el salto del bloque previo, si existe, o la etiqueta de la cabecera. |
| L73–75 | La función local `Estable(o)` recibe una fuente candidata y obtiene su ubicación. |
| L76 | Si es literal, devuelve si es entero válido. |
| L77 | Si es ubicación, consulta sus definiciones. |
| L78–79 | Rechaza una variable si hay llamadas, o cualquier ubicación definida dentro del ciclo por una instrucción que no se haya movido. |
| L80–81 | Exige alguna definición ya movida o que domine al bloque previo. Evita usar un operando antes de estar definido. Devuelve ese resultado al filtro del candidato. |

#### Movimiento efectivo y resultado

| Línea | Qué hace |
| --- | --- |
| L84–87 | Inicia otra repetición para descubrir invariantes que dependan de otros recién movidos. |
| L88–90 | Recorre las instrucciones pertenecientes al cuerpo. |
| L91 | Descarta las ya movidas, destinos no temporales y conversiones de tipo. |
| L92 | Exige una sola definición del temporal, operación total y ambas fuentes estables. |
| L93–94 | Todos los usos deben estar dentro del ciclo y dominados por el cálculo original; dentro del mismo bloque deben aparecer después. |
| L95 | Quita el envoltorio de su posición actual en la lista `codigo`. |
| L96 | **Aquí se optimiza el orden:** inserta el mismo envoltorio delante del punto de entrada elegido. No cambia la operación ni los operandos. |
| L97 | Registra `Ciclo: invariante movido antes de ...`. |
| L98–99 | Recuerda el movimiento y permite otra ronda de candidatos dependientes. |
| L101 | Repite mientras encuentre candidatos nuevos. |
| L102 | Si movió algo, retorna `true` a `Mover`, que reconstruirá el análisis con el orden actualizado. |
| L104 | Si ninguna instrucción se pudo mover, retorna `false`; `Mover` termina y `Optimizar` crea la salida final. |

#### `EsTotal(q)`: estable no significa seguro

**Recibe:** un cuádruplo candidato. **Retorna:** `bool` a L92 de `MoverUnaVez`. No cambia la instrucción.

| Línea | Qué comprueba |
| --- | --- |
| L109–110 | Toma las dos fuentes. |
| L111 | Exige operandos enteros admitidos. |
| L112 | Si el resultado es booleano, permite comparaciones enteras. |
| L113 | Para los demás casos exige resultado entero. |
| L114 | Identifica la ubicación de la primera fuente. |
| L115–116 | Permite producto por literal cero. |
| L117 | Permite resta de una ubicación consigo misma. |
| L118 | Permite división por literal entero distinto de cero y de menos uno. Devuelve falso para otros cálculos no demostrados seguros. |

**Traza concreta de E7:** `vI = 0` está en la entrada previa; `vN` proviene de `PARAMETRO`; nadie lo redefine en el ciclo; `t2` solo se define en `t2 = vN / 2` y solo lo lee `IMP(t2)` después. L92 y L94 permiten moverlo. L96 lo coloca antes de `L2`. La suma que incrementa `vI` no cumple estos criterios.

**Traza de E9:** `Estable` puede aceptar `vN` y `vD`, pero `EsTotal` no acepta un divisor variable. Por tanto L92 ejecuta `continue`, no llega a L95–96 y devuelve el código sin mover la división.

### 2.10. Del retorno del optimizador a lo que ve la maestra

Abre [`RepresentacionesIntermedias.cs`](../Automatas/RepresentacionesIntermedias.cs) y [`Form1.cs`](../Automatas/Form1.cs).

| Archivo y líneas | Entrada, acción y destino de la salida |
| --- | --- |
| Representaciones, L72–75 | `Construir(resultado)` recibe una de las dos versiones y copia sus diagnósticos. |
| Representaciones, L79 | `GeneradorTriplos.Generar(resultado.Instrucciones)` devuelve la lista de triplos de esa versión. |
| Representaciones, L80 | `GeneradorCodigoP.Generar(...)` devuelve instrucciones P con su efecto sobre la pila. |
| Representaciones, L81 | `FormateadorNotaciones.Generar(resultado)` usa las expresiones fuente conservadas, por eso Notaciones no cambia a expresiones optimizadas. |
| Representaciones, L82 | Devuelve `ResultadoRepresentaciones` al formulario, que lo guarda en `vistasOriginal` o `vistasOptimizado`. |
| Representaciones, L84–87 | Ante error de representación devuelve listas vacías y el diagnóstico; el formulario detiene la publicación. |
| `CostoEjecucion.cs`, `CalculadorCostoEjecucion.Calcular()` | Recibe IR, vistas y tabla de ámbitos; devuelve costos original y optimizado. |
| `CostoEjecucion.cs`, `CostoP()` | Pondera cada instrucción P; `load` y `store` incluyen los bytes transferidos. |
| `CostoEjecucion.cs`, `Ciclos()` | Busca saltos que vuelven a una etiqueta dominadora y estima iteraciones de `POR`, `MIENT` y `REPT` cuando son constantes. |
| Representaciones, L118 | Cuenta cuádruplos de la versión recibida. |
| Representaciones, L119 | Cuenta operadores binarios y negaciones. |
| Representaciones, L120–121 | Cuenta objetos temporales distintos que aparecen en destinos o fuentes. |
| Representaciones, L122 | Cuenta instrucciones P, incluidas las directivas/etiquetas que emitió el conversor. |
| Representaciones, L123–129 | Empieza en altura cero, cuenta `load`/`store`, suma `CambioPila` y conserva la altura máxima de evaluación. |
| `Form1`, `MostrarCostoEjecucion(tabla)` | Construye el resumen dinámico de la pestaña **Costo de ejecución** para ambas versiones. |
| `Form1`, `MostrarDetalleCostos()` | Muestra el porcentaje de memoria y de trabajo por variable de la versión elegida. |
| `Form1`, `MostrarVersionIntermedio()` | Crea un formateador con los nombres del original para conservar la identificación de homónimos. |
| `Form1`, selector | Cambiar de Original a Optimizado solo elige la versión guardada; no vuelve a ejecutar el optimizador. |
| `Form1`, L255 | Si no hay comparación disponible, no llena vistas. |
| `Form1`, L256–258 | Elige el IR y las representaciones según Original/Optimizado. |
| `Form1`, L259 | Limpia las filas de la vista anterior. |
| `Form1`, L260–265 | Formatea la versión elegida como texto y Código P y los asigna a sus controles. |
| `Form1`, L266–274 | Llena cuádruplos y sus ayudas con línea, tipos y función. |
| `Form1`, L276–281 | Llena los triplos convertidos. |
| `Form1`, L283–287 | Llena Notaciones desde los árboles fuente de esa versión, que son los mismos en ambas. |

**Caso especial de E7:** la comparación puede mostrar el mismo texto en Original y Optimizado para la división. La optimización consiste en su **posición**, indicada por `Ciclo: ...`; se comprueba en Tres direcciones o Cuádruplos. **Costo de ejecución** estima iteraciones solo cuando los límites son constantes; en E7 el límite depende del argumento de la llamada, por eso la fila queda como `N/D` y no simula un ahorro de tiempo.

## 3. Tomar las riendas y depurar

### 3.1. Ruta de exposición sugerida

| Orden | Ejemplo | Idea que demuestra | Archivo para abrir después |
| --- | --- | --- | --- |
| 1 | E1 | Tres reglas encadenadas: calcular, sustituir, eliminar. | `OptimizadorCodigoIntermedio.cs`, L134–137; `FlujoOptimizacion.cs`, L151–155. |
| 2 | E2 | Simplificar sin conocer el valor. | `OptimizadorCodigoIntermedio.cs`, L251–259. |
| 3 | E3 | Reutilizar sin confundir valores antiguos. | `OptimizadorCodigoIntermedio.cs`, L150–170. |
| 4 | E4 y su contraste | Unir información de caminos. | `FlujoOptimizacion.cs`, L86–99. |
| 5 | E5 | La condición modifica el grafo y lo vuelve a analizar. | `MirillaIntermedia.cs`, L82–101. |
| 6 | E6 | Evitar funciones intermediarias sin perder efectos. | `MirillaIntermedia.cs`, L28–70. |
| 7 | E7 y E9 | Sacar un cálculo cuando es seguro, conservarlo cuando no. | `InvariantesDeCiclo.cs`, L91–118. |
| 8 | E8 | Conservar el valor anterior a una llamada usando hechos entre bloques. | `FlujoOptimizacion.cs`, L112–123 y L126–159. |

### 3.2. Puntos de interrupción y qué inspeccionar

| Punto | Ventana de variables: qué buscar |
| --- | --- |
| `Form1.MostrarCodigoIntermedio`, L175 | `resultado.Instrucciones`: todavía es el IR original. |
| `Optimizar`, L45 | `codigo[i].Antes`, `codigo[i].Despues`: referencias inicialmente iguales. |
| `ConstantesDeEntrada`, L88 | En E4, `previas`: comprobar el `10` común, o `10/20` tras modificar el ejemplo. |
| `Reescribir`, L134 | `q`, `a`, `b`, `op`: la fuente ya puede estar propagada aunque `q` todavía sea la instrucción anterior. |
| `Reescribir`, L151 | En E3, `expresion`, `previa.Destino` y `previa.Version`. |
| `RecorrerInverso`, L155 | `aplicar` debe ser `true`; `q.Destino` no estaba vivo. |
| `RedirigirDelegadas`, L65 | En E6, `q.Fuente1` es `fA`, `destino` es `fC`; la reescritura mantiene `q.Destino` como receptor del retorno. |
| `SimplificarSaltos`, L83–84 | En E5, `valor` decide entre eliminar la condición o volverla salto directo. |
| `MoverUnaVez`, L95 | En E7, `q` es la división; revisar `cabecera`, `previo` e `insercion`. Avanzar una línea para ver el cambio de índice. |
| `Optimizar`, L62 | `optimizado.Instrucciones` y `cambios` son el retorno completo hacia el formulario. |

Los números `t1`, `t2` y `L1` son nombres de presentación. Para comparar ubicaciones internamente, busca el objeto `Simbolo` o el objeto temporal: dos variables con el mismo texto pueden pertenecer a ámbitos distintos.

### 3.3. Resultados observados al verificar esta guía

Los nueve bloques `sharpc` de este documento se cargaron directamente en el formulario compilado Debug/x64, se analizaron con el AFD SQLite real y se compararon en Original/Optimizado. Se comprobó que cada ejemplo mostrara su regla esperada; E9 mostró `Sin cambios`.

También se verificaron las variantes de contraste de E3 (resultado sobrescrito), E4 (ramas divergentes), E6 (intermediaria con impresión propia) y E7 (argumento de cero vueltas), además de los 16 enlaces locales de esta guía.

| Ejemplo | Cuádruplos Original → Optimizado | Instrucciones P Original → Optimizado |
| --- | --- | --- |
| E1 | 3 → 2 | 10 → 4 |
| E2 | 15 → 15 | 37 → 25 |
| E3 | 13 → 13 | 24 → 22 |
| E4 | 10 → 9 | 19 → 15 |
| E5 | 11 → 6 | 20 → 8 |
| E6 | 29 → 13 | 45 → 21 |
| E7 | 19 → 19 | 33 → 33 |
| E8 | 12 → 11 | 22 → 20 |
| E9 | 19 → 19 | 33 → 33 |

Los conteos corresponden a los ejemplos completos, incluidas las instrucciones de funciones y etiquetas. No deben compararse con un fragmento aislado de una función. Las salidas descritas en cada ejemplo son la semántica esperada, no una consola de ejecución de SharpC.

La batería de regresión del proyecto incluye pruebas de equivalencia y casos de seguridad en [`PruebasOptimizacion.cs`](../tests/Automatas.Pruebas/PruebasOptimizacion.cs) y [`PruebasGeneracionCompleta.cs`](../tests/Automatas.Pruebas/PruebasGeneracionCompleta.cs). Para ejecutarla:

```bash
dotnet run --project tests/Automatas.Pruebas/Automatas.Pruebas.csproj
```

### 3.4. Preguntas cortas para cerrar la explicación

- **¿Quién decide la optimización?** Las pasadas sobre cuádruplos; el formulario solo inicia el proceso, guarda versiones y presenta resultados.
- **¿Global significa analizar valores entre funciones?** Aquí significa cruzar bloques del CFG dentro de cada marco. No se especializan funciones a partir de sus argumentos; la mirilla de delegadas es una transformación aparte.
- **¿Se modifica el código original?** No. Se reemplaza `Despues` en envoltorios y se crea otra lista de cuádruplos.
- **¿Se eliminan todas las asignaciones sin uso?** No. La eliminación por vivacidad se limita a copias temporales sin conversión; no quita asignaciones del usuario ni operaciones con posibles fallos.
- **¿Cualquier invariante puede salir del ciclo?** No. Debe tener operandos disponibles, destino temporal de definición única, usos correctos y una operación segura incluso con cero vueltas.
- **¿Por qué una suma desconocida puede reutilizarse, pero no moverse antes del bucle?** Reutilizar aprovecha una ejecución anterior que ya tuvo que completarse. Adelantarla podría provocar un desbordamiento en un camino donde nunca se iba a ejecutar.
- **¿Dónde están los retornos?** `Optimizar` devuelve las dos versiones; `Plegar`/`Identidad` devuelven éxito más `out valor`; el CFG devuelve mapas/conjuntos; las pasadas `void` entregan sus efectos a través de objetos compartidos.
- **¿Dónde se explica el alcance general?** En el [plan de optimización](plan-optimizacion.md) y el [recorrido desde tres perspectivas](flujo-optimizacion-tres-perspectivas.md).
