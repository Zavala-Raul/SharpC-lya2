using System;
using System.Collections.Generic;
using System.Linq;
using Automatas;

internal static partial class Program
{
    private static List<(string Nombre, Action Accion)> CrearCasosOptimizacion()
    {
        ResultadoOptimizacion Optimizar(string cuerpo) => new OptimizadorCodigoIntermedio().Optimizar(GenerarCuerpo(cuerpo));
        var casos = new List<(string, Action)>();

        casos.Add(("O01 Demostración, reporte, métricas, vistas y metadatos", () =>
        {
            const string cuerpo = "ENT vR = 2 + 3 * 4; IMP(vR);";
            var r = Optimizar(cuerpo);
            var a = ConstructorRepresentaciones.Construir(r.Original);
            var b = ConstructorRepresentaciones.Construir(r.Optimizado);
            Requerir(a.Errores.Count == 0 && b.Errores.Count == 0, "Falló una conversión de vistas.");
            var ma = new MetricasCodigoIntermedio(r.Original, a);
            var mb = new MetricasCodigoIntermedio(r.Optimizado, b);
            Requerir((ma.Cuadruplos, ma.Operaciones, ma.Temporales, ma.InstruccionesP, ma.Cargas, ma.Almacenamientos, ma.AlturaMaxima)
                == (3, 2, 1, 10, 5, 2, 2), "Métricas originales incorrectas.");
            Requerir((mb.Cuadruplos, mb.Operaciones, mb.Temporales, mb.InstruccionesP, mb.Cargas, mb.Almacenamientos, mb.AlturaMaxima)
                == (2, 0, 0, 4, 2, 1, 1), "Métricas optimizadas incorrectas.");
            var original = r.Original.Instrucciones[1];
            var copia = r.Optimizado.Instrucciones[0];
            Requerir(original.Operacion == "+" && copia.Operacion == "=" && copia.Fuente1.Texto == "14" &&
                original.Destino == copia.Destino && original.Linea == copia.Linea &&
                original.PosicionToken == copia.PosicionToken && original.TipoResultado == copia.TipoResultado,
                "Se modificó el original o se perdieron metadatos.");
            Requerir(r.Cambios.Count == 2 && r.Cambios[0].Despues == null && r.Cambios[1].Despues == copia,
                "El reporte debe mostrar eliminación y reemplazo.");
            Requerir(a.Notaciones.Select(n => (n.Origen, n.Infija, n.Prefija, n.Postfija))
                .SequenceEqual(b.Notaciones.Select(n => (n.Origen, n.Infija, n.Prefija, n.Postfija))),
                "Notaciones debe seguir mostrando la fuente.");
            ComprobarEquivalenciaRepresentaciones(r.Optimizado, AnalizarParaGeneracion(cuerpo).TablaAmbitos,
                new[] { "14" });
        }));

        void Ejecutable(string nombre, string cuerpo, string[] salida, Action<ResultadoOptimizacion> revisar,
            params object[] entradas)
        {
            casos.Add((nombre, () =>
            {
                var analisis = AnalizarParaGeneracion(cuerpo);
                var r = new OptimizadorCodigoIntermedio().Optimizar(new GeneradorCodigoIntermedio().Generar(analisis));
                foreach (var ir in new[] { r.Original, r.Optimizado })
                {
                    ValidarEnlaces(ir);
                    var salidaIr = new MaquinaPrueba(ir, analisis.TablaAmbitos, entradas).Ejecutar();
                    Requerir(salidaIr.SequenceEqual(salida), "Salida inesperada: " + string.Join(" / ", salidaIr));
                    if (entradas.Length == 0) ComprobarEquivalenciaRepresentaciones(ir, analisis.TablaAmbitos, salida);
                }
                revisar(r);
            }));
        }

        Ejecutable("O02 Identidades y subexpresión común con operandos desconocidos",
            "FUNC ENT fSuma(ENT vX, ENT vY) { ENT vA = vX + vY; ENT vB = vX + vY; REGR vB * 1; } " +
            "ENT vR = fSuma(2,3); IMP(vR);", new[] { "5" }, r =>
            Requerir(r.Optimizado.Instrucciones.Count(q => q.Operacion == "+") == 1 &&
                r.Cambios.Any(c => c.Reglas.Contains("Subexpresión común local")) &&
                r.Cambios.Any(c => c.Reglas.Contains("Identidad entera")), "Falta subexpresión común o identidad."));

        Ejecutable("O03 Invalidar al reasignar un operando o el resultado disponible",
            "FUNC ENT fSuma(ENT vX, ENT vY) { ENT vA = vX + vY; vA = 30; ENT vB = vX + vY; " +
            "vX = 6; ENT vC = vX + vY; IMP(vB); REGR vC; } ENT vR = fSuma(2,3); IMP(vR);",
            new[] { "5", "9" }, r => Requerir(r.Optimizado.Instrucciones.Count(q => q.Operacion == "+") == 3,
                "No se debe reutilizar una suma con valores obsoletos."));

        Ejecutable("O04 LEER corta hechos previos y la rama toma el valor dinámico",
            "ENT vX = 2; ENT vA = vX + 3; LEER(vX); ENT vB = vX + 3; " +
            "SI(vB > 8) { vA = 20; } SINO { vA = 30; } IMP(vA + 1);", new[] { "21" }, r =>
            Requerir(r.Optimizado.Instrucciones.Any(q => q.Operacion == "+" && q.Fuente1.Simbolo?.Nombre == "vX") &&
                r.Optimizado.Instrucciones.Count(q => q.Operacion == "LEER") == 1,
                "La lectura no debe reemplazarse con la constante anterior."), 10d);

        Ejecutable("O05 Temporal reutilizado y división ENT antes de promover",
            "ENT vR = 1 + (2 * 3 * 4); DEC vD = (2 - 7) / 2; IMP(vR); IMP(vD);",
            new[] { "25", "-2" }, r =>
            Requerir(r.Optimizado.Instrucciones.Any(q => q.Destino?.Tipo == "DEC" && q.TipoResultado == "ENT" &&
                q.Operacion == "=" && q.Fuente1.Texto == "-2"), "La división o promoción cambió."));

        Ejecutable("O06 Plegado booleano permite eliminar una rama inalcanzable",
            "SI(!(1 > 2 | FALS)) { IMP(7); } SINO { IMP(9); }", new[] { "7" }, r =>
            Requerir(!r.Optimizado.Instrucciones.Any(q => q.Operacion == "SALTO_FALSO") &&
                r.Optimizado.Instrucciones.Count(q => q.Operacion == "IMP") == 1 &&
                r.Cambios.Any(c => c.Reglas.Contains("Flujo global: código inalcanzable")), "No se eliminó la rama muerta."));

        casos.Add(("O07 Conservar operaciones con semántica incierta o posible fallo", () =>
        {
            var r = Optimizar("ENT vA = 2147483647 + 1; ENT vB = (1 / 0) * 1; ENT vC = 2 ^ 3; " +
                "DEC vD = 1.2 + 3.4; BOOL vN = NUL; SI(vN == FALS) { }");
            ValidarEnlaces(r.Optimizado);
            var preservadas = r.Original.Instrucciones.Where(q => new[] { "+", "/", "^", "==" }.Contains(q.Operacion));
            Requerir(preservadas.All(q => r.Optimizado.Instrucciones.Contains(q)),
                "Se plegó o quitó una operación excluida.");
        }));

        casos.Add(("O08 Conservar capturas y orden de argumentos al cruzar una llamada", () =>
        {
            var r = Optimizar("ENT vA; LEER(vA); FUNC ENT fCambiar() { vA = 9; REGR 2; } " +
                "FUNC ENT fCombinar(ENT vX, ENT vY) { REGR vX * 10 + vY; } " +
                "ENT vR = fCombinar(vA, fCambiar()); IMP(vR);");
            ValidarEnlaces(r.Optimizado);
            var primerArg = r.Optimizado.Instrucciones.First(q => q.Operacion == "ARGUMENTO");
            Requerir(primerArg.Fuente1.EsTemporal && r.Optimizado.Instrucciones.Any(q => q.Operacion == "=" &&
                q.Destino == primerArg.Fuente1), "Se perdió el valor capturado antes de la llamada.");
        }));

        casos.Add(("O09 Un diagnóstico de generación bloquea la optimización", () =>
        {
            var r = Optimizar("ENT vA = 1; ROMPER;");
            Requerir(r.Original.Errores.Count == 1 && r.Original == r.Optimizado && r.Cambios.Count == 0,
                "No debe publicarse un resultado optimizado con errores.");
        }));

        const string prefijoRama = "BOOL vCond; LEER(vCond); ENT vA = 4; SI(vCond) { vA = 10; } SINO { ";
        Ejecutable("O10 Flujo global conserva una constante común a las dos ramas",
            prefijoRama + "vA = 10; } IMP(vA + 1);", new[] { "11" }, r =>
            Requerir(r.Cambios.Any(c => c.Reglas.Contains("Flujo global: propagación de constantes")) &&
                r.Optimizado.Instrucciones.Single(q => q.Operacion == "IMP").Fuente1.Texto == "11", "No se unieron los hechos."), false);
        Ejecutable("O11 Flujo global no elige una constante si las ramas difieren",
            prefijoRama + "vA = 20; } IMP(vA + 1);", new[] { "21" }, r =>
            Requerir(r.Optimizado.Instrucciones.Any(q => q.Operacion == "+" && q.Fuente1.Simbolo?.Nombre == "vA"),
                "Se propagó un valor distinto entre ramas."), false);

        Ejecutable("O12 Mirilla redirige una cadena de delegadas y quita los cuerpos",
            "FUNC ENT fA(ENT vX) { REGR fB(vX); } FUNC ENT fB(ENT vY) { REGR fC(vY); } " +
            "FUNC ENT fC(ENT vZ) { IMP(vZ); REGR vZ * 2; } IMP(fA(5));", new[] { "5", "10" }, r =>
            Requerir(r.Optimizado.Instrucciones.Single(q => q.Operacion == "LLAMAR").Fuente1.Simbolo.Nombre == "fC" &&
                r.Optimizado.Instrucciones.Single(q => q.Operacion == "FUNCION").Destino.Simbolo.Nombre == "fC",
                "Quedó una llamada o cuerpo intermediario."));
        Ejecutable("O13 Mirilla respeta el padre léxico y las promociones",
            "FUNC ENT fGlobal(ENT vX) { REGR vX; } " +
            "FUNC DEC fExterior(ENT vBase) { FUNC ENT fInterior(ENT vX) { REGR vBase + vX; } " +
            "REGR fInterior(vBase); } FUNC DEC fPromueve(ENT vX) { REGR fGlobal(vX); } " +
            "IMP(fExterior(4)); IMP(fPromueve(9));", new[] { "8", "9" }, r =>
            Requerir(r.Optimizado.Instrucciones.Count(q => q.Operacion == "LLAMAR") == 4,
                "Se eliminó una llamada que necesita promoción o marco léxico."));

        const string bucle = "FUNC VAC fPrueba(ENT vN, ENT vVueltas) { ENT vI = 0; MIENT(vI < vVueltas) { " +
            "IMP(vN / 2); vI = vI + 1; } } ";
        Ejecutable("O14 El invariante se coloca delante de la cabecera, no en la vuelta",
            bucle + "fPrueba(9,3);", new[] { "4", "4", "4" }, r =>
            {
                var qs = r.Optimizado.Instrucciones.ToList();
                var div = qs.Single(q => q.Operacion == "/");
                var cabecera = qs.Single(q => q.Operacion == "ETIQUETA" && q.FuncionContenedora != null &&
                    qs.Any(s => s.Operacion == "SALTO" && s.Destino == q.Destino));
                Requerir(qs.IndexOf(div) < qs.IndexOf(cabecera) && r.Cambios.Any(c => c.Antes.Operacion == "/" &&
                    c.Reglas.Any(regla => regla.StartsWith("Ciclo:"))), "El cálculo no quedó en el preencabezado.");
            });
        Ejecutable("O15 Cero iteraciones y divisiones que pueden fallar",
            bucle + "fPrueba(9,0); FUNC VAC fRiesgo(ENT vN, ENT vD) { ENT vI = 0; MIENT(vI < vN) { IMP(vN / vD); " +
            "vI = vI + 1; } } fRiesgo(0,0);", Array.Empty<string>(), r =>
            Requerir(!r.Cambios.Any(c => c.Antes.FuncionContenedora?.Nombre == "fRiesgo" &&
                c.Reglas.Any(regla => regla.StartsWith("Ciclo:"))), "Se adelantó una operación que depende de la vuelta o puede fallar."));
        Ejecutable("O16 Una llamada en el bucle puede cambiar un operando capturado",
            "FUNC VAC fExterior(ENT vN) { FUNC VAC fCambia() { vN = vN + 2; } " +
            "ENT vI = 0; MIENT(vI < 2) { IMP(vN / 2); fCambia(); vI = vI + 1; } } fExterior(2);",
            new[] { "1", "2" }, r => Requerir(!r.Cambios.Any(c => c.Antes.Operacion == "/" &&
                c.Reglas.Any(regla => regla.StartsWith("Ciclo:"))), "Se movió un cálculo que lee una variable modificada por una llamada."));
        Ejecutable("O17 Mirilla de delegada VAC entre hermanas con captura léxica",
            "FUNC VAC fExterior(ENT vN) { FUNC VAC fA() { fB(); } FUNC VAC fB() { IMP(vN); } fA(); } fExterior(7);",
            new[] { "7" }, r => Requerir(!r.Optimizado.Instrucciones.Any(q => q.Operacion == "FUNCION" &&
                q.Destino.Simbolo.Nombre == "fA") && r.Optimizado.Instrucciones.Any(q => q.Operacion == "LLAMAR" &&
                q.Fuente1.Simbolo.Nombre == "fB"), "La llamada VAC no se redirigió a la hermana."));
        return casos;
    }
}
