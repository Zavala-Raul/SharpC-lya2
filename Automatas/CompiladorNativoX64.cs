using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Automatas
{
    internal sealed class ResultadoCompilacionNativa
    {
        public ResultadoCompilacionNativa(
            bool exitoso,
            string rutaAsm,
            string rutaObj,
            string rutaExe,
            string registro,
            string mensajeError)
        {
            Exitoso = exitoso;
            RutaAsm = rutaAsm ?? "";
            RutaObj = rutaObj ?? "";
            RutaExe = rutaExe ?? "";
            Registro = registro ?? "";
            MensajeError = mensajeError ?? "";
        }

        public bool Exitoso { get; }
        public string RutaAsm { get; }
        public string RutaObj { get; }
        public string RutaExe { get; }
        public string Registro { get; }
        public string MensajeError { get; }
    }

    internal static class CompiladorNativoX64
    {
        public static string BuscarNasm()
        {
            string enPath = BuscarEnPath("nasm.exe", preferirSinEspacios: false);
            if (enPath != null) return enPath;

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidatos =
            {
                Path.Combine(localApp, "bin", "NASM", "nasm.exe"),
                @"C:\Program Files\NASM\nasm.exe",
                @"C:\Program Files (x86)\NASM\nasm.exe"
            };
            foreach (string ruta in candidatos)
            {
                if (!string.IsNullOrEmpty(ruta) && File.Exists(ruta)) return ruta;
            }
            return null;
        }

        public static string BuscarGcc()
        {
            // Preferir rutas sin espacios para evitar errores de ld.exe (MinGW).
            string[] fijos =
            {
                @"C:\DEV\mingw64\bin\gcc.exe",
                @"C:\mingw64\bin\gcc.exe",
                @"C:\msys64\ucrt64\bin\gcc.exe",
                @"C:\msys64\mingw64\bin\gcc.exe"
            };
            foreach (string ruta in fijos)
            {
                if (File.Exists(ruta)) return ruta;
            }

            string enPathSinEspacios = BuscarEnPath("gcc.exe", preferirSinEspacios: true);
            if (enPathSinEspacios != null) return enPathSinEspacios;

            return BuscarEnPath("gcc.exe", preferirSinEspacios: false);
        }

        public static ResultadoCompilacionNativa Compilar(
            string codigoAsm,
            string directorioSalida = null,
            string nombreBase = "programa")
        {
            var log = new StringBuilder();
            if (string.IsNullOrWhiteSpace(codigoAsm))
            {
                return new ResultadoCompilacionNativa(false, "", "", "", "",
                    "No hay código ensamblador generado.");
            }

            string nasm = BuscarNasm();
            if (nasm == null)
            {
                return new ResultadoCompilacionNativa(false, "", "", "", "",
                    "No se encontró nasm.exe en el sistema.");
            }

            string gcc = BuscarGcc();
            if (gcc == null)
            {
                return new ResultadoCompilacionNativa(false, "", "", "", "",
                    "No se encontró gcc.exe (MinGW-w64) en el sistema.");
            }

            string dir = string.IsNullOrWhiteSpace(directorioSalida)
                ? Path.Combine(Path.GetTempPath(), "SharpC_Build")
                : directorioSalida;
            Directory.CreateDirectory(dir);

            string archivoAsm = nombreBase + ".asm";
            string archivoObj = nombreBase + ".obj";
            string archivoExe = nombreBase + ".exe";
            string rutaAsm = Path.Combine(dir, archivoAsm);
            string rutaObj = Path.Combine(dir, archivoObj);
            string rutaExe = Path.Combine(dir, archivoExe);

            // NASM falla si el archivo .asm lleva BOM UTF-8.
            File.WriteAllText(rutaAsm, codigoAsm, new UTF8Encoding(false));

            var resNasm = EjecutarHerramienta(nasm, $"-f win64 \"{archivoAsm}\" -o \"{archivoObj}\"", dir, null);
            log.AppendLine("[nasm] " + (resNasm.ExitCode == 0 ? "OK -> " + rutaObj : "ERROR"));
            if (!string.IsNullOrWhiteSpace(resNasm.Salida)) log.AppendLine(resNasm.Salida);
            if (resNasm.ExitCode != 0)
            {
                return new ResultadoCompilacionNativa(false, rutaAsm, "", "", log.ToString().Trim(),
                    "Error al ensamblar con NASM:\r\n" + resNasm.Salida);
            }

            string dirGcc = Path.GetDirectoryName(gcc);
            var resGcc = EjecutarHerramienta(gcc, $"\"{archivoObj}\" -o \"{archivoExe}\" -lm", dir, dirGcc);
            log.AppendLine("[gcc link] " + (resGcc.ExitCode == 0 ? "OK -> " + rutaExe : "ERROR"));
            if (!string.IsNullOrWhiteSpace(resGcc.Salida)) log.AppendLine(resGcc.Salida);
            if (resGcc.ExitCode != 0)
            {
                return new ResultadoCompilacionNativa(false, rutaAsm, rutaObj, "", log.ToString().Trim(),
                    "Error al enlazar con GCC:\r\n" + resGcc.Salida);
            }

            return new ResultadoCompilacionNativa(true, rutaAsm, rutaObj, rutaExe, log.ToString().Trim(), "");
        }

        public static void EjecutarEnConsola(string rutaExe)
        {
            if (string.IsNullOrWhiteSpace(rutaExe) || !File.Exists(rutaExe))
            {
                throw new FileNotFoundException("No se encontró el ejecutable generado.", rutaExe);
            }

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{rutaExe}\" & echo. & echo [Programa finalizado - presione una tecla para cerrar] & pause >nul\"",
                WorkingDirectory = Path.GetDirectoryName(rutaExe),
                UseShellExecute = true
            };
            Process.Start(psi);
        }

        private static string BuscarEnPath(string nombreArchivo, bool preferirSinEspacios)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            var carpetas = pathEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in carpetas)
            {
                string carpeta = raw.Trim().Trim('"');
                if (string.IsNullOrEmpty(carpeta)) continue;
                if (preferirSinEspacios && carpeta.IndexOf(' ') >= 0) continue;
                try
                {
                    string candidato = Path.Combine(carpeta, nombreArchivo);
                    if (File.Exists(candidato)) return candidato;
                }
                catch
                {
                }
            }
            return null;
        }

        private static (int ExitCode, string Salida) EjecutarHerramienta(
            string ejecutable,
            string argumentos,
            string directorioTrabajo,
            string carpetaExtraPath)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ejecutable,
                Arguments = argumentos,
                WorkingDirectory = directorioTrabajo,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (!string.IsNullOrEmpty(carpetaExtraPath))
            {
                string actual = psi.EnvironmentVariables["PATH"] ?? "";
                psi.EnvironmentVariables["PATH"] = carpetaExtraPath + ";" + actual;
            }

            using (var proc = Process.Start(psi))
            {
                string stdout = proc.StandardOutput.ReadToEnd();
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                var sb = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(stdout)) sb.AppendLine(stdout.TrimEnd());
                if (!string.IsNullOrWhiteSpace(stderr)) sb.AppendLine(stderr.TrimEnd());
                return (proc.ExitCode, sb.ToString().Trim());
            }
        }
    }
}
