using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Automatas
{
    internal sealed class VariableCosto
    {
        public VariableCosto(Simbolo simbolo, int bytes)
        {
            Simbolo = simbolo;
            Bytes = bytes;
        }

        public Simbolo Simbolo { get; }
        public int Bytes { get; }
        public double PorcentajeMemoria { get; set; }
        public int Accesos { get; set; }
        public long Ejecuciones { get; set; }
        public double Costo { get; set; }
        public double PorcentajeCosto { get; set; }
        public bool Incierto { get; set; }
        public string Nombre => Simbolo.Nombre + " (" + Simbolo.Tipo + ")";
        public string Region => Simbolo.Region?.Nombre ?? "—";
    }

    internal sealed class RubroCosto
    {
        public RubroCosto(string nombre)
        {
            Nombre = nombre;
        }

        public string Nombre { get; }
        public int Instrucciones { get; set; }
        public long Ejecuciones { get; set; }
        public double Costo { get; set; }
        public double PorcentajeCosto { get; set; }
        public List<string> Operaciones { get; } = new List<string>();

        public void Registrar(string operacion, long frecuencia, double peso)
        {
            Instrucciones++;
            Ejecuciones += frecuencia;
            Costo += peso;
            if (!string.IsNullOrEmpty(operacion) && !Operaciones.Contains(operacion))
                Operaciones.Add(operacion);
        }
    }

    internal sealed class CicloCosto
    {
        public CicloCosto(string etiqueta, string tipo, long? iteraciones, string observacion)
        {
            Etiqueta = etiqueta;
            Tipo = tipo;
            Iteraciones = iteraciones;
            Observacion = observacion;
        }

        public string Etiqueta { get; }
        public string Tipo { get; }
        public long? Iteraciones { get; }
        public string Observacion { get; }
        public bool Certero => Iteraciones.HasValue;
    }

    internal sealed class ReporteCostoEjecucion
    {
        public ReporteCostoEjecucion(IReadOnlyList<VariableCosto> variables,
            IReadOnlyList<RubroCosto> desglose, IReadOnlyList<CicloCosto> ciclos,
            double costoTotal, int accesosMemoria, int bytesVariables, bool hayDatosInciertos)
        {
            Variables = variables;
            Desglose = desglose;
            Ciclos = ciclos;
            CostoTotal = costoTotal;
            AccesosMemoria = accesosMemoria;
            BytesVariables = bytesVariables;
            HayDatosInciertos = hayDatosInciertos;
        }

        public IReadOnlyList<VariableCosto> Variables { get; }
        public IReadOnlyList<RubroCosto> Desglose { get; }
        public IReadOnlyList<CicloCosto> Ciclos { get; }
        public double CostoTotal { get; }
        public int AccesosMemoria { get; }
        public int BytesVariables { get; }
        public bool HayDatosInciertos { get; }
    }

    internal static class CalculadorCostoEjecucion
    {
        public static ReporteCostoEjecucion Calcular(ResultadoCodigoIntermedio ir,
            ResultadoRepresentaciones vistas, TablaAmbitos tabla)
        {
            if (ir == null) throw new ArgumentNullException(nameof(ir));
            if (vistas == null) throw new ArgumentNullException(nameof(vistas));
            if (tabla == null) throw new ArgumentNullException(nameof(tabla));

            bool hayDatosInciertos;
            var ciclos = new List<CicloCosto>();
            var frecuencias = CalcularFrecuencias(ir.Instrucciones, ciclos, out hayDatosInciertos);
            var variables = CrearVariables(tabla);
            int bytesVariables = variables.Sum(v => v.Bytes);
            var porSimbolo = variables.ToDictionary(v => v.Simbolo);

            var temporales = new RubroCosto("Temporales");
            var constantes = new RubroCosto("Constantes");
            var operaciones = new RubroCosto("Operaciones");
            var saltos = new RubroCosto("Saltos");
            var llamadas = new RubroCosto("Llamadas y pila");
            var servicios = new RubroCosto("Entrada / salida");
            var todosLosRubros = new[] { temporales, constantes, operaciones, saltos, llamadas, servicios };

            double total = 0;
            int accesos = 0;

            foreach (var instruccion in vistas.CodigoP)
            {
                double pesoBase = Peso(instruccion, tabla);
                if (pesoBase <= 0) continue;

                long frecuencia = 1;
                if (instruccion.Origen != null && frecuencias.TryGetValue(instruccion.Origen, out var f))
                    frecuencia = f;

                double peso = pesoBase * frecuencia;
                total += peso;

                if (instruccion.Operacion == "load" || instruccion.Operacion == "store")
                {
                    var simbolo = instruccion.Operando?.Simbolo;
                    if (simbolo != null && porSimbolo.TryGetValue(simbolo, out var variable))
                    {
                        variable.Accesos++;
                        variable.Ejecuciones += frecuencia;
                        variable.Costo += peso;
                        variable.Incierto |= frecuencia <= 0 && hayDatosInciertos;
                        accesos++;
                    }
                    else if (instruccion.Operando?.EsTemporal == true)
                    {
                        temporales.Registrar(instruccion.Operacion, frecuencia, peso);
                    }
                    else
                    {
                        constantes.Registrar(instruccion.Operacion, frecuencia, peso);
                    }
                    continue;
                }

                ClasificarRubro(instruccion.Operacion, operaciones, saltos, llamadas, servicios)
                    .Registrar(instruccion.Operacion, frecuencia, peso);
            }

            foreach (var variable in variables)
            {
                variable.PorcentajeMemoria = bytesVariables == 0
                    ? 0 : 100.0 * variable.Bytes / bytesVariables;
                variable.Incierto |= hayDatosInciertos && ciclos.Any(c => !c.Certero);
                variable.PorcentajeCosto = total == 0
                    ? 0 : 100.0 * variable.Costo / total;
            }

            var desglose = todosLosRubros.Where(r => r.Instrucciones > 0).ToList();
            foreach (var rubro in desglose)
            {
                rubro.PorcentajeCosto = total == 0 ? 0 : 100.0 * rubro.Costo / total;
            }

            return new ReporteCostoEjecucion(variables, desglose, ciclos, total, accesos,
                bytesVariables, hayDatosInciertos);
        }

        private static RubroCosto ClasificarRubro(string operacion, RubroCosto operaciones,
            RubroCosto saltos, RubroCosto llamadas, RubroCosto servicios)
        {
            switch (operacion)
            {
                case "add": case "sub": case "mul": case "div": case "pow": case "not":
                case "eq": case "ne": case "lt": case "gt": case "le": case "ge":
                case "and": case "or":
                    return operaciones;
                case "jmp": case "jfalse":
                    return saltos;
                case "call": case "arg": case "ret": case "retv":
                    return llamadas;
                default:
                    return servicios;
            }
        }

        private static List<VariableCosto> CrearVariables(TablaAmbitos tabla)
        {
            return tabla.Simbolos
                .Where(s => (s.Clase == "VARIABLE" || s.Clase == "PARAMETRO") &&
                            s.TamanoBytes.HasValue && s.TamanoBytes.Value > 0)
                .Select(s => new VariableCosto(s, s.TamanoBytes.Value))
                .ToList();
        }

        private static Dictionary<Cuadruplo, long> CalcularFrecuencias(
            IReadOnlyList<Cuadruplo> instrucciones, List<CicloCosto> ciclos, out bool hayDatosInciertos)
        {
            var frecuencias = instrucciones.ToDictionary(q => q, q => 1L);
            hayDatosInciertos = false;
            var etiquetas = new Dictionary<string, int>();
            for (int i = 0; i < instrucciones.Count; i++)
            {
                var q = instrucciones[i];
                if (q.Operacion == "ETIQUETA" && q.Destino != null &&
                    !etiquetas.ContainsKey(q.Destino.Texto)) etiquetas.Add(q.Destino.Texto, i);
            }

            var vistos = new HashSet<string>();
            for (int salto = 0; salto < instrucciones.Count; salto++)
            {
                var q = instrucciones[salto];
                if (!EsSalto(q) || q.Destino == null) continue;
                if (!etiquetas.TryGetValue(q.Destino.Texto, out int cabecera) || cabecera >= salto) continue;
                string clave = cabecera + ":" + salto;
                if (!vistos.Add(clave)) continue;

                string tipo;
                string observacion;
                long? iteraciones = EstimarIteraciones(instrucciones, cabecera, salto,
                    out tipo, out observacion);
                long factor = iteraciones ?? 1;
                if (!iteraciones.HasValue) hayDatosInciertos = true;
                ciclos.Add(new CicloCosto(q.Destino.Texto, tipo, iteraciones, observacion));
                for (int i = cabecera; i <= salto; i++)
                    frecuencias[instrucciones[i]] *= factor;
            }
            return frecuencias;
        }

        private static bool EsSalto(Cuadruplo q) => q.Operacion == "SALTO" || q.Operacion == "SALTO_FALSO";

        private static long? EstimarIteraciones(IReadOnlyList<Cuadruplo> instrucciones,
            int cabecera, int salto, out string tipo, out string observacion)
        {
            tipo = "Ciclo";
            observacion = "condición dependiente de datos";
            var saltoCuadruplo = instrucciones[salto];
            if (cabecera + 1 >= instrucciones.Count) return null;

            if (saltoCuadruplo.Operacion == "SALTO")
            {
                if (cabecera > 0 && instrucciones[cabecera - 1].Operacion == "=" &&
                    cabecera + 2 < salto && instrucciones[cabecera + 1].Operacion != "SALTO_FALSO")
                {
                    tipo = "POR";
                    return EstimarPor(instrucciones, cabecera, salto, out observacion);
                }

                tipo = "MIENT";
                var condicion = instrucciones[cabecera + 1];
                bool? valor = BooleanoConstante(condicion);
                if (valor == false)
                {
                    observacion = "condición falsa: cero vueltas";
                    return 0;
                }
                observacion = valor == true ? "condición siempre verdadera" : "condición dependiente de datos";
                return null;
            }

            tipo = "REPT";
            if (salto == 0) return null;
            bool? hasta = BooleanoConstante(instrucciones[salto - 1]);
            if (hasta == true)
            {
                observacion = "HASTA(VDD): una vuelta";
                return 1;
            }
            observacion = hasta == false ? "HASTA(FALS): ciclo infinito" : "condición dependiente de datos";
            return null;
        }

        private static long? EstimarPor(IReadOnlyList<Cuadruplo> instrucciones,
            int cabecera, int salto, out string observacion)
        {
            observacion = "inicialización, límite o paso no constante";
            if (salto == 0 || cabecera + 2 >= salto) return null;
            var inicializacion = instrucciones[cabecera - 1];
            var condicion = instrucciones[cabecera + 1];
            var saltoFalso = instrucciones[cabecera + 2];
            var incremento = instrucciones[salto - 1];
            if (inicializacion.Operacion != "=" || saltoFalso.Operacion != "SALTO_FALSO") return null;
            if (!EsComparacion(condicion.Operacion)) return null;

            long? inicio = Entero(inicializacion.Fuente1);
            long? limite = Entero(condicion.Fuente2);
            string comparador = condicion.Operacion;
            if (!inicio.HasValue || !limite.HasValue || !MismaUbicacion(inicializacion.Destino, condicion.Fuente1))
            {
                long? limiteInvertido = Entero(condicion.Fuente1);
                if (!limiteInvertido.HasValue || !MismaUbicacion(inicializacion.Destino, condicion.Fuente2)) return null;
                inicio = Entero(inicializacion.Fuente1);
                limite = limiteInvertido;
                comparador = Invertir(comparador);
            }
            if (!inicio.HasValue || !limite.HasValue || comparador == null) return null;

            long? paso = null;
            bool pasoDirecto = MismaUbicacion(incremento.Destino, inicializacion.Destino) &&
                MismaUbicacion(incremento.Fuente1, inicializacion.Destino);
            bool pasoInverso = MismaUbicacion(incremento.Destino, inicializacion.Destino) &&
                MismaUbicacion(incremento.Fuente2, inicializacion.Destino);
            long? magnitud = pasoDirecto ? Entero(incremento.Fuente2) :
                pasoInverso ? Entero(incremento.Fuente1) : null;
            if (!magnitud.HasValue) return null;
            if (incremento.Operacion == "+") paso = magnitud.Value;
            else if (incremento.Operacion == "-") paso = -magnitud.Value;
            else return null;
            if (paso.Value == 0) return null;

            observacion = "paso " + paso.Value.ToString(CultureInfo.InvariantCulture);
            return ContarVueltas(inicio.Value, limite.Value, paso.Value, comparador);
        }

        private static long ContarVueltas(long inicio, long limite, long paso, string comparador)
        {
            if (paso > 0)
            {
                long diferencia = limite - inicio;
                if (comparador == "<") return diferencia <= 0 ? 0 : (diferencia + paso - 1) / paso;
                if (comparador == "<=") return diferencia < 0 ? 0 : diferencia / paso + 1;
                return 0;
            }
            long retroceso = -paso;
            long distancia = inicio - limite;
            if (comparador == ">") return distancia <= 0 ? 0 : (distancia + retroceso - 1) / retroceso;
            if (comparador == ">=") return distancia < 0 ? 0 : distancia / retroceso + 1;
            return 0;
        }

        private static bool EsComparacion(string operacion) =>
            operacion == "==" || operacion == "<>" || operacion == "<" ||
            operacion == ">" || operacion == "<=" || operacion == ">=";

        private static string Invertir(string comparador)
        {
            switch (comparador)
            {
                case "<": return ">";
                case "<=": return ">=";
                case ">": return "<";
                case ">=": return "<=";
                default: return comparador;
            }
        }

        private static bool MismaUbicacion(OperandoIntermedio a, OperandoIntermedio b)
        {
            if (a == null || b == null) return false;
            if (a.Simbolo != null || b.Simbolo != null) return ReferenceEquals(a.Simbolo, b.Simbolo);
            return a.Texto == b.Texto;
        }

        private static long? Entero(OperandoIntermedio operando)
        {
            if (operando == null || operando.Simbolo != null || operando.EsTemporal) return null;
            if (operando.Tipo == "ENT" && long.TryParse(operando.Texto,
                NumberStyles.Integer, CultureInfo.InvariantCulture, out long entero)) return entero;
            if (operando.Tipo == "DEC" && double.TryParse(operando.Texto,
                NumberStyles.Float, CultureInfo.InvariantCulture, out double decimalValor) &&
                decimalValor == Math.Truncate(decimalValor) &&
                decimalValor >= long.MinValue && decimalValor <= long.MaxValue) return (long)decimalValor;
            return null;
        }

        private static bool? BooleanoConstante(Cuadruplo q)
        {
            if (q == null) return null;
            if (q.Operacion == "SALTO_FALSO") return OperandoBooleano(q.Fuente1);
            bool? directo = OperandoBooleano(q.Fuente1);
            if (q.Operacion == "=") return directo;
            if (q.Operacion == "!") return directo.HasValue ? !directo.Value : (bool?)null;
            long? a = Entero(q.Fuente1);
            long? b = Entero(q.Fuente2);
            if (a.HasValue && b.HasValue)
            {
                switch (q.Operacion)
                {
                    case "==": return a.Value == b.Value;
                    case "<>": return a.Value != b.Value;
                    case "<": return a.Value < b.Value;
                    case ">": return a.Value > b.Value;
                    case "<=": return a.Value <= b.Value;
                    case ">=": return a.Value >= b.Value;
                }
            }
            bool? izquierda = OperandoBooleano(q.Fuente1);
            bool? derecha = OperandoBooleano(q.Fuente2);
            if (!izquierda.HasValue || !derecha.HasValue) return null;
            switch (q.Operacion)
            {
                case "==": return izquierda.Value == derecha.Value;
                case "<>": return izquierda.Value != derecha.Value;
                case "&&": return izquierda.Value && derecha.Value;
                case "||": return izquierda.Value || derecha.Value;
                default: return null;
            }
        }

        private static bool? OperandoBooleano(OperandoIntermedio operando)
        {
            if (operando == null) return null;
            if (operando.Texto == "VDD") return true;
            if (operando.Texto == "FALS") return false;
            return null;
        }

        private static double Peso(InstruccionP instruccion, TablaAmbitos tabla)
        {
            switch (instruccion.Operacion)
            {
                case "label":
                case "func":
                case "endfunc":
                case "param":
                    return 0;
                case "load":
                case "store":
                    return 1 + TamanoOperando(instruccion.Operando);
                case "div":
                case "pow":
                    return 4;
                case "add":
                case "sub":
                case "mul":
                case "not":
                    return 2;
                case "call":
                    return 2 + TamanoMarco(instruccion.Operando, tabla);
                case "jmp":
                case "jfalse":
                case "ret":
                case "retv":
                case "arg":
                case "eq":
                case "ne":
                case "lt":
                case "gt":
                case "le":
                case "ge":
                case "and":
                case "or":
                    return 1;
                default:
                    return 2;
            }
        }

        private static int TamanoMarco(OperandoIntermedio operando, TablaAmbitos tabla)
        {
            if (operando?.Simbolo == null) return 0;
            var funcion = tabla.Funciones.FirstOrDefault(f => f.Nombre == operando.Simbolo.Nombre);
            return funcion?.TamanoMarcoBytes ?? 0;
        }

        private static int TamanoOperando(OperandoIntermedio operando)
        {
            if (operando?.Simbolo?.TamanoBytes.HasValue == true) return operando.Simbolo.TamanoBytes.Value;
            if (operando == null) return 4;
            try
            {
                int tamano = CatalogoTipos.ObtenerTamanoBytes(operando.Tipo);
                return tamano > 0 ? tamano : 4;
            }
            catch (ArgumentException)
            {
                return 4;
            }
        }
    }
}
