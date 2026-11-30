using System;
using System.Collections.Generic;
using System.Linq;
using Automatas;

internal static partial class Program
{
    private static List<(string Nombre, Action Accion)> CrearCasosCostoEjecucion()
    {
        var casos = new List<(string, Action)>();

        ReporteCostoEjecucion CalcularCosto(string cuerpo)
        {
            var analisis = AnalizarParaGeneracion(cuerpo);
            var ir = new GeneradorCodigoIntermedio().Generar(analisis);
            var vistas = ConstructorRepresentaciones.Construir(ir);
            Requerir(vistas.Errores.Count == 0, "Falló la conversión del costo.");
            return CalculadorCostoEjecucion.Calcular(ir, vistas, analisis.TablaAmbitos);
        }

        casos.Add(("C01 Bytes y porcentaje por variable según símbolo", () =>
        {
            var costo = CalcularCosto("ENT vA; DEC vB; BOOL vC; CAR vD; TXT vE;");
            Requerir(costo.BytesVariables == 23, "El total debe ser 23 bytes.");
            var a = costo.Variables.Single(v => v.Simbolo.Nombre == "vA");
            var b = costo.Variables.Single(v => v.Simbolo.Nombre == "vB");
            var c = costo.Variables.Single(v => v.Simbolo.Nombre == "vC");
            Requerir(a.Bytes == 4 && b.Bytes == 8 && c.Bytes == 1, "Tamaños por tipo incorrectos.");
            Requerir(Math.Abs(a.PorcentajeMemoria - 100.0 * 4 / 23) < 0.000001,
                "Porcentaje de vA incorrecto.");
            Requerir(Math.Abs(c.PorcentajeMemoria - 100.0 / 23) < 0.000001,
                "Porcentaje de vC incorrecto.");
            Requerir(Math.Abs(costo.Variables.Sum(v => v.PorcentajeMemoria) - 100.0) < 0.000001,
                "Los porcentajes de memoria deben sumar 100.");
        }));

        casos.Add(("C02 POR con límites constantes multiplica el costo", () =>
        {
            var costo = CalcularCosto(
                "POR(ENT vI = 0; vI < 3; vI = vI + 1) { IMP(vI); }");
            Requerir(costo.Ciclos.Count == 1, "Debe detectarse un ciclo.");
            var ciclo = costo.Ciclos[0];
            Requerir(ciclo.Tipo == "POR" && ciclo.Iteraciones == 3 && ciclo.Certero,
                "El POR debe estimarse en tres iteraciones.");
            Requerir(!costo.HayDatosInciertos, "Este ciclo no debe quedar como incierto.");
            Requerir(costo.CostoTotal > 0, "El costo dinámico debe ser positivo.");
        }));

        casos.Add(("C03 Ciclos anidados conservan ambos factores", () =>
        {
            var costo = CalcularCosto(
                "POR(ENT vI = 0; vI < 3; vI = vI + 1) { " +
                "POR(ENT vJ = 0; vJ < 2; vJ = vJ + 1) { IMP(vI); } }");
            Requerir(costo.Ciclos.Count == 2, "Deben detectarse dos ciclos.");
            Requerir(costo.Ciclos.Any(c => c.Iteraciones == 3) &&
                costo.Ciclos.Any(c => c.Iteraciones == 2), "Factores de ciclos anidados incorrectos.");
        }));

        casos.Add(("C04 MIENT constante y condición dependiente de datos", () =>
        {
            var falso = CalcularCosto("MIENT(FALS) { IMP(1); }");
            Requerir(falso.Ciclos.Count == 1 && falso.Ciclos[0].Iteraciones == 0,
                "MIENT(FALS) debe estimarse en cero vueltas.");

            var variable = CalcularCosto(
                "ENT vLIM; LEER(vLIM); ENT vI = 0; MIENT(vI < vLIM) { vI = vI + 1; }");
            Requerir(variable.Ciclos.Count == 1 && !variable.Ciclos[0].Certero,
                "Una condición dependiente de datos debe quedar como N/D.");
            Requerir(variable.HayDatosInciertos, "La estimación debe marcarse como incierta.");
        }));

        casos.Add(("C05 El desglose suma exactamente el costo total en original y optimizado", () =>
        {
            const string cuerpo = "ENT vR = 2 + 3 * 4; IMP(vR);";
            var analisis = AnalizarParaGeneracion(cuerpo);
            var originalIr = new GeneradorCodigoIntermedio().Generar(analisis);
            var comparacion = new OptimizadorCodigoIntermedio().Optimizar(originalIr);
            var vistasOrig = ConstructorRepresentaciones.Construir(comparacion.Original);
            var vistasOpt = ConstructorRepresentaciones.Construir(comparacion.Optimizado);

            var costoOrig = CalculadorCostoEjecucion.Calcular(comparacion.Original, vistasOrig, analisis.TablaAmbitos);
            var costoOpt = CalculadorCostoEjecucion.Calcular(comparacion.Optimizado, vistasOpt, analisis.TablaAmbitos);

            double sumaOrig = costoOrig.Variables.Sum(v => v.Costo) + costoOrig.Desglose.Sum(d => d.Costo);
            double sumaOpt = costoOpt.Variables.Sum(v => v.Costo) + costoOpt.Desglose.Sum(d => d.Costo);
            Requerir(Math.Abs(costoOrig.CostoTotal - 41.0) < 0.000001 && Math.Abs(sumaOrig - 41.0) < 0.000001,
                "El desglose original debe sumar exactamente 41.00.");
            Requerir(Math.Abs(costoOpt.CostoTotal - 17.0) < 0.000001 && Math.Abs(sumaOpt - 17.0) < 0.000001,
                "El desglose optimizado debe sumar exactamente 17.00.");
            double pctOrig = costoOrig.Variables.Sum(v => v.PorcentajeCosto) + costoOrig.Desglose.Sum(d => d.PorcentajeCosto);
            Requerir(Math.Abs(pctOrig - 100.0) < 0.000001, "Los porcentajes de costo deben sumar 100%.");
        }));

        return casos;
    }
}
