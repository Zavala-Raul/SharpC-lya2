using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Automatas;

internal static partial class Program
{
    private static List<(string Nombre, Action Accion)> CrearCasosEnsambladorX64()
    {
        var casos = new List<(string, Action)>();
        string dirPruebas = Path.Combine(Path.GetTempPath(), "SharpC_TestBuild");

        string[] EjecutarNativo(string nombreBase, string cuerpo, params string[] entradas)
        {
            var analisis = AnalizarParaGeneracion(cuerpo);
            var genIr = new GeneradorCodigoIntermedio().Generar(analisis);
            Requerir(genIr.Errores.Count == 0, "Falló generación IR.");
            var opt = new OptimizadorCodigoIntermedio().Optimizar(genIr);

            string[] salidaOrig = CompilarYCorrer(nombreBase + "_orig", opt.Original, analisis.TablaAmbitos, dirPruebas, entradas);
            string[] salidaOpt = CompilarYCorrer(nombreBase + "_opt", opt.Optimizado, analisis.TablaAmbitos, dirPruebas, entradas);
            Requerir(salidaOrig.SequenceEqual(salidaOpt),
                "Difiere Original vs Optimizado:\n  Orig: " + string.Join(" | ", salidaOrig) +
                "\n  Opt : " + string.Join(" | ", salidaOpt));
            return salidaOpt;
        }

        string[] CompilarYCorrer(
            string nombreBase,
            ResultadoCodigoIntermedio ir,
            TablaAmbitos tabla,
            string dir,
            string[] entradas)
        {
            var resAsm = new GeneradorEnsambladorX64().Generar(ir.Instrucciones, tabla);
            Requerir(resAsm.Exitoso, "Error ASM: " + string.Join("; ", resAsm.Errores.Select(e => e.Mensaje)));

            var resBin = CompiladorNativoX64.Compilar(resAsm.CodigoAsm, dir, nombreBase);
            Requerir(resBin.Exitoso, "Error compilación nativa: " + resBin.MensajeError);
            Requerir(File.Exists(resBin.RutaAsm) && File.Exists(resBin.RutaObj) && File.Exists(resBin.RutaExe),
                "Faltan archivos generados (.asm/.obj/.exe).");

            var psi = new ProcessStartInfo
            {
                FileName = resBin.RutaExe,
                WorkingDirectory = dir,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var proc = Process.Start(psi))
            {
                if (entradas != null && entradas.Length > 0)
                {
                    foreach (string linea in entradas)
                    {
                        proc.StandardInput.WriteLine(linea);
                    }
                }
                proc.StandardInput.Close();
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                bool exited = proc.WaitForExit(10000);
                Requerir(exited, "Tiempo agotado al ejecutar .exe nativo.");
                Requerir(proc.ExitCode == 0, "Código de salida != 0 (" + proc.ExitCode + "): " + stderr);
                return stdout.Replace("\r\n", "\n").TrimEnd('\n').Split(new[] { '\n' }, StringSplitOptions.None);
            }
        }

        casos.Add(("X01 Aritmética ENT, precedencia, división y potencia", () =>
        {
            var outp = EjecutarNativo("x01",
                "ENT vA = 2 + 3 * 4; ENT vB = (20 - 5) / 3; ENT vC = 2 ^ 10; IMP(vA); IMP(vB); IMP(vC);");
            Requerir(outp.SequenceEqual(new[] { "14", "5", "1024" }), "Salida: " + string.Join(" | ", outp));
        }));

        casos.Add(("X02 Decimales DEC y promoción implícita ENT a DEC", () =>
        {
            var outp = EjecutarNativo("x02",
                "FUNC DEC fAgregar(DEC vImporte) { REGR vImporte + 1; } " +
                "ENT vCantidad = 2; DEC vPrecio = 3.5; DEC vTotal = vCantidad * vPrecio; " +
                "DEC vPromo = fAgregar(2); DEC vPow = 2.0 ^ 3; " +
                "IMP(vTotal); IMP(vPromo); IMP(vPow);");
            Requerir(outp.SequenceEqual(new[] { "7", "3", "8" }), "Salida: " + string.Join(" | ", outp));
        }));

        casos.Add(("X03 Control de flujo SI/SINO, POR, MIENT, REPT/HASTA, ENCASO y ROMPER", () =>
        {
            var outp = EjecutarNativo("x03",
                "ENT vSum = 0; " +
                "POR (ENT vI = 1; vI <= 4; vI = vI + 1) { SI (vI == 3) { ROMPER; } vSum = vSum + vI; } " +
                "IMP(vSum); " +
                "ENT vM = 3; MIENT (vM > 0) { IMP(vM); vM = vM - 1; } " +
                "ENT vR = 0; REPT { vR = vR + 2; } HASTA (vR >= 6); IMP(vR); " +
                "ENT vOp = 2; ENCASO(vOp) { 1: IMP(10); ROMPER; 2: IMP(20); ROMPER; DFCT: IMP(99); ROMPER; }");
            Requerir(outp.SequenceEqual(new[] { "3", "3", "2", "1", "6", "20" }), "Salida: " + string.Join(" | ", outp));
        }));

        casos.Add(("X04 Funciones, 6 parámetros en pila x64, VAC y recursión", () =>
        {
            var outp = EjecutarNativo("x04",
                "FUNC ENT fFact(ENT vN) { SI (vN <= 1) { REGR 1; } REGR vN * fFact(vN - 1); } " +
                "FUNC ENT fFib(ENT vN) { SI (vN <= 1) { REGR vN; } REGR fFib(vN - 1) + fFib(vN - 2); } " +
                "FUNC ENT fSuma6(ENT vA, ENT vB, ENT vC, ENT vD, ENT vE, ENT vF) { REGR vA + vB + vC + vD + vE + vF; } " +
                "FUNC VAC fSaludo(TXT vQuien) { IMP(\"Hola \" + vQuien); } " +
                "IMP(fFact(5)); IMP(fFib(7)); IMP(fSuma6(1, 2, 3, 4, 5, 6)); fSaludo(\"SharpC\");");
            Requerir(outp.SequenceEqual(new[] { "120", "13", "21", "Hola SharpC" }), "Salida: " + string.Join(" | ", outp));
        }));

        casos.Add(("X05 TXT UTF-8, concatenación mixta, CAR, BOOL e INTER", () =>
        {
            var outp = EjecutarNativo("x05",
                "ENT vX = 10; ENT vY = 20; INTER(ENT, vX, vY); " +
                "BOOL vB = FALS; SI ((vX > vY) & !(FALS)) { vB = VDD; } " +
                "CAR vC = 'Z'; " +
                "DEC vD = 2.5; " +
                "TXT vT = \"Res: \" + vX + \" \" + vD + \" \" + vB + \" \" + vC; " +
                "IMP(vT); " +
                "SI (vT <> \"otro\") { IMP(\"distinto\"); } " +
                "IMP(\"Café\");");
            Requerir(outp.SequenceEqual(new[] { "Res: 20 2.5 VDD Z", "distinto", "Café" }),
                "Salida: " + string.Join(" | ", outp));
        }));

        casos.Add(("X06 Entrada LEER interactiva y servicios de consola", () =>
        {
            var outp = EjecutarNativo("x06",
                "ENT vEdad; DEC vPeso; BOOL vOk; TXT vNombre; " +
                "LEER(vEdad); LEER(vPeso); LEER(vOk); LEER(vNombre); " +
                "LIMP(); FONCOL(\"000000\"); TXTCOL(\"FFFFFF\"); POS(0, 0); " +
                "IMP(vNombre + \":\" + (vEdad + 1) + \":\" + vPeso + \":\" + vOk); " +
                "SLTLN(1); IMPREP(\"*\", 4);",
                "21", "68.5", "VDD", "Raúl");
            Requerir(outp.SequenceEqual(new[] { "Raúl:22:68.5:VDD", "", "****" }),
                "Salida: " + string.Join(" | ", outp));
        }));

        return casos;
    }
}
