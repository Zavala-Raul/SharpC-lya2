using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Automatas
{
    internal sealed class ResultadoEnsambladorX64
    {
        public ResultadoEnsambladorX64(string codigoAsm, IReadOnlyList<(int Linea, string Mensaje)> errores)
        {
            CodigoAsm = codigoAsm ?? "";
            Errores = errores ?? new List<(int, string)>().AsReadOnly();
        }

        public string CodigoAsm { get; }
        public IReadOnlyList<(int Linea, string Mensaje)> Errores { get; }
        public bool Exitoso => Errores.Count == 0 && !string.IsNullOrWhiteSpace(CodigoAsm);
    }

    internal sealed class GeneradorEnsambladorX64
    {
        private sealed class Procedimiento
        {
            public string EtiquetaAsm;
            public string Epilogo;
            public Simbolo Funcion;
            public List<Cuadruplo> Instrucciones = new List<Cuadruplo>();
            public List<Cuadruplo> Parametros = new List<Cuadruplo>();
            public Dictionary<string, int> SlotsLocales = new Dictionary<string, int>(StringComparer.Ordinal);
            public Dictionary<int, int> SlotsSimbolos = new Dictionary<int, int>();
            public int MaxArgumentosLlamada = 4;
            public int ScratchTxt1;
            public int FrameSize;
        }

        public ResultadoEnsambladorX64 Generar(IReadOnlyList<Cuadruplo> instrucciones, TablaAmbitos tabla)
        {
            var errores = new List<(int Linea, string Mensaje)>();
            if (instrucciones == null)
            {
                errores.Add((1, "ENSAMBLADOR: no hay instrucciones intermedias para traducir."));
                return new ResultadoEnsambladorX64("", errores.AsReadOnly());
            }

            try
            {
                var generador = new Sesion(instrucciones, tabla);
                string codigo = generador.Construir();
                return new ResultadoEnsambladorX64(codigo, errores.AsReadOnly());
            }
            catch (Exception ex)
            {
                errores.Add((1, "ENSAMBLADOR: " + ex.Message));
                return new ResultadoEnsambladorX64("", errores.AsReadOnly());
            }
        }

        private sealed class Sesion
        {
            private readonly IReadOnlyList<Cuadruplo> instrucciones;
            private readonly TablaAmbitos tabla;
            private readonly Dictionary<string, string> cadenas = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly List<(string Etiqueta, byte[] Bytes)> listaCadenas = new List<(string, byte[])>();
            private readonly Dictionary<long, string> decimales = new Dictionary<long, string>();
            private readonly List<(string Etiqueta, long Bits)> listaDecimales = new List<(string, long)>();
            private readonly Dictionary<Simbolo, string> globales = new Dictionary<Simbolo, string>();
            private readonly List<Simbolo> listaGlobales = new List<Simbolo>();
            private readonly Dictionary<Simbolo, Procedimiento> mapaFunciones = new Dictionary<Simbolo, Procedimiento>();
            private readonly Dictionary<Simbolo, List<string>> tiposParametrosPorFuncion = new Dictionary<Simbolo, List<string>>();
            private readonly HashSet<string> externosSet = new HashSet<string>(StringComparer.Ordinal);
            private readonly List<string> externosOrdenados = new List<string>();
            private readonly HashSet<string> helpersSet = new HashSet<string>(StringComparer.Ordinal);
            private readonly List<string> helpersOrdenados = new List<string>();
            private readonly HashSet<string> datosRtSet = new HashSet<string>(StringComparer.Ordinal);
            private readonly StringBuilder cuerpo = new StringBuilder();

            public Sesion(IReadOnlyList<Cuadruplo> instrucciones, TablaAmbitos tabla)
            {
                this.instrucciones = instrucciones;
                this.tabla = tabla;
            }

            public string Construir()
            {
                var procMain = new Procedimiento
                {
                    EtiquetaAsm = "main",
                    Epilogo = "_epilogue_main",
                    Funcion = null
                };
                var procedimientos = new List<Procedimiento> { procMain };

                // 1. Separar instrucciones por procedimiento y recolectar parámetros de funciones.
                foreach (var q in instrucciones)
                {
                    Procedimiento proc;
                    if (q.FuncionContenedora == null)
                    {
                        proc = procMain;
                    }
                    else
                    {
                        if (!mapaFunciones.TryGetValue(q.FuncionContenedora, out proc))
                        {
                            proc = new Procedimiento
                            {
                                EtiquetaAsm = NombreFuncionAsm(q.FuncionContenedora),
                                Epilogo = "_epilogue_f" + q.FuncionContenedora.Numero.ToString(CultureInfo.InvariantCulture),
                                Funcion = q.FuncionContenedora
                            };
                            mapaFunciones.Add(q.FuncionContenedora, proc);
                            procedimientos.Add(proc);
                        }
                    }

                    if (q.Operacion == "FUNCION" || q.Operacion == "FIN_FUNCION")
                    {
                        continue;
                    }
                    if (q.Operacion == "PARAMETRO")
                    {
                        proc.Parametros.Add(q);
                        RegistrarTipoParametro(q);
                        continue;
                    }
                    proc.Instrucciones.Add(q);
                }

                // Completar tipos de parámetros desde TablaAmbitos si existen.
                if (tabla != null)
                {
                    foreach (var s in tabla.Simbolos)
                    {
                        if (s.Clase != "FUNCION") continue;
                        var f = tabla.ObtenerFuncion(s);
                        if (f != null && !tiposParametrosPorFuncion.ContainsKey(s))
                        {
                            var tipos = new List<string>();
                            foreach (var p in f.Parametros) tipos.Add(p.tipo);
                            tiposParametrosPorFuncion[s] = tipos;
                        }
                    }
                }

                // 2. Determinar qué símbolos van en .bss (globales o compartidos entre ámbitos de función).
                RegionMemoria regionPrincipal = (tabla != null && tabla.Regiones.Count > 0) ? tabla.Regiones[0] : null;
                foreach (var q in instrucciones)
                {
                    MarcarSiGlobal(q.Destino, q.FuncionContenedora, regionPrincipal);
                    MarcarSiGlobal(q.Fuente1, q.FuncionContenedora, regionPrincipal);
                    MarcarSiGlobal(q.Fuente2, q.FuncionContenedora, regionPrincipal);
                }
                foreach (var q in instrucciones)
                {
                    RegistrarLiterales(q.Destino);
                    RegistrarLiterales(q.Fuente1);
                    RegistrarLiterales(q.Fuente2);
                }

                // 3. Calcular slots locales y tamaño de marco alineado a 16 bytes por procedimiento.
                foreach (var proc in procedimientos)
                {
                    PrepararMarco(proc);
                }

                // 4. Emitir instrucciones de cada procedimiento (y registrar helpers usados bajo demanda).
                foreach (var proc in procedimientos)
                {
                    EmitirProcedimiento(proc);
                }

                // 5. Ensamblar archivo NASM 100% autocontenido.
                var asm = new StringBuilder();
                asm.AppendLine("; Generado automáticamente por SharpC (NASM x86-64 / Windows 11)");
                asm.AppendLine("default rel");
                asm.AppendLine();

                foreach (string ext in externosOrdenados)
                {
                    asm.Append("extern ").AppendLine(ext);
                }
                if (externosOrdenados.Count > 0) asm.AppendLine();

                asm.AppendLine("global main");
                asm.AppendLine();

                asm.AppendLine("section .data");
                EmitirDatosRuntime(asm);
                foreach (var c in listaCadenas)
                {
                    asm.Append("    ").Append(c.Etiqueta).Append(" db ");
                    if (c.Bytes.Length == 0)
                    {
                        asm.AppendLine("0");
                    }
                    else
                    {
                        for (int i = 0; i < c.Bytes.Length; i++)
                        {
                            asm.Append(c.Bytes[i].ToString(CultureInfo.InvariantCulture)).Append(", ");
                        }
                        asm.AppendLine("0");
                    }
                }
                foreach (var d in listaDecimales)
                {
                    asm.Append("    ").Append(d.Etiqueta).Append(" dq 0x")
                       .AppendLine(d.Bits.ToString("X16", CultureInfo.InvariantCulture));
                }
                asm.AppendLine();

                asm.AppendLine("section .bss");
                foreach (var g in listaGlobales)
                {
                    asm.Append("    ").Append(globales[g]).AppendLine(" resq 1");
                }
                asm.AppendLine();

                asm.AppendLine("section .text");
                asm.Append(cuerpo.ToString());

                if (helpersOrdenados.Count > 0)
                {
                    asm.AppendLine("; --- Subrutinas auxiliares SharpC (x86-64 puro) ---");
                    foreach (string h in helpersOrdenados)
                    {
                        EmitirHelper(asm, h);
                    }
                }

                return asm.ToString();
            }

            private void UsarExterno(string nombre)
            {
                if (externosSet.Add(nombre))
                {
                    externosOrdenados.Add(nombre);
                }
            }

            private void UsarDatoRt(string nombre)
            {
                datosRtSet.Add(nombre);
            }

            private void UsarHelper(string nombre)
            {
                if (!helpersSet.Add(nombre)) return;

                switch (nombre)
                {
                    case "_rt_init_consola":
                        UsarExterno("SetConsoleOutputCP");
                        UsarExterno("SetConsoleCP");
                        UsarExterno("__acrt_iob_func");
                        UsarExterno("setvbuf");
                        break;
                    case "_rt_imp_ent":
                        UsarExterno("printf");
                        UsarDatoRt("_fmt_ent");
                        break;
                    case "_rt_imp_dec":
                        UsarExterno("printf");
                        UsarDatoRt("_fmt_dec");
                        break;
                    case "_rt_imp_bool":
                        UsarExterno("printf");
                        UsarDatoRt("_fmt_str");
                        UsarDatoRt("_str_vdd");
                        UsarDatoRt("_str_fals");
                        break;
                    case "_rt_imp_car":
                        UsarExterno("printf");
                        UsarDatoRt("_fmt_car");
                        break;
                    case "_rt_imp_txt":
                        UsarExterno("printf");
                        UsarDatoRt("_fmt_str");
                        UsarDatoRt("_str_vacia");
                        break;
                    case "_rt_leer_linea":
                        UsarExterno("__acrt_iob_func");
                        UsarExterno("fgets");
                        UsarExterno("strlen");
                        break;
                    case "_rt_leer_ent":
                        UsarHelper("_rt_leer_linea");
                        UsarExterno("strtoll");
                        break;
                    case "_rt_leer_dec":
                        UsarHelper("_rt_leer_linea");
                        UsarExterno("strtod");
                        break;
                    case "_rt_leer_bool":
                        UsarHelper("_rt_leer_linea");
                        UsarExterno("strlen");
                        UsarExterno("strcmp");
                        UsarDatoRt("_str_uno");
                        UsarDatoRt("_str_vdd");
                        UsarDatoRt("_str_verd");
                        UsarDatoRt("_str_verdadero");
                        UsarDatoRt("_str_true");
                        break;
                    case "_rt_leer_car":
                        UsarHelper("_rt_leer_linea");
                        break;
                    case "_rt_leer_txt":
                        UsarHelper("_rt_leer_linea");
                        UsarExterno("strlen");
                        UsarExterno("malloc");
                        UsarExterno("memcpy");
                        UsarDatoRt("_str_vacia");
                        break;
                    case "_rt_ent_a_txt":
                        UsarExterno("malloc");
                        UsarExterno("snprintf");
                        UsarDatoRt("_fmt_ll");
                        UsarDatoRt("_str_vacia");
                        break;
                    case "_rt_dec_a_txt":
                        UsarExterno("malloc");
                        UsarExterno("snprintf");
                        UsarDatoRt("_fmt_g");
                        UsarDatoRt("_str_vacia");
                        break;
                    case "_rt_bool_a_txt":
                        UsarDatoRt("_str_vdd");
                        UsarDatoRt("_str_fals");
                        break;
                    case "_rt_car_a_txt":
                        UsarExterno("malloc");
                        UsarDatoRt("_str_vacia");
                        break;
                    case "_rt_txt_concat":
                        UsarExterno("strlen");
                        UsarExterno("malloc");
                        UsarExterno("memcpy");
                        UsarDatoRt("_str_vacia");
                        break;
                    case "_rt_txt_cmp":
                        UsarExterno("strcmp");
                        UsarDatoRt("_str_vacia");
                        break;
                    case "_rt_pow_ent":
                        break;
                    case "_rt_limp":
                        UsarExterno("GetStdHandle");
                        UsarExterno("GetConsoleScreenBufferInfo");
                        UsarExterno("FillConsoleOutputCharacterA");
                        UsarExterno("FillConsoleOutputAttribute");
                        UsarExterno("SetConsoleCursorPosition");
                        break;
                    case "_rt_tecl":
                        UsarExterno("_isatty");
                        UsarExterno("_getch");
                        UsarExterno("getchar");
                        break;
                    case "_rt_foncol":
                    case "_rt_txtcol":
                        UsarExterno("GetStdHandle");
                        UsarExterno("GetConsoleScreenBufferInfo");
                        UsarExterno("strtol");
                        UsarExterno("SetConsoleTextAttribute");
                        UsarDatoRt(nombre == "_rt_foncol" ? "_str_cero" : "_str_ef");
                        break;
                    case "_rt_pos":
                        UsarExterno("GetStdHandle");
                        UsarExterno("GetConsoleScreenBufferInfo");
                        UsarExterno("SetConsoleCursorPosition");
                        break;
                    case "_rt_sltln":
                        UsarExterno("putchar");
                        break;
                    case "_rt_imprep":
                        UsarExterno("__acrt_iob_func");
                        UsarExterno("fputs");
                        UsarExterno("putchar");
                        UsarDatoRt("_str_vacia");
                        break;
                }

                helpersOrdenados.Add(nombre);
            }

            private void RegistrarTipoParametro(Cuadruplo q)
            {
                if (q.FuncionContenedora == null || q.Destino == null) return;
                List<string> lista;
                if (!tiposParametrosPorFuncion.TryGetValue(q.FuncionContenedora, out lista))
                {
                    lista = new List<string>();
                    tiposParametrosPorFuncion[q.FuncionContenedora] = lista;
                }
                int idx = 0;
                if (q.Fuente1 != null) int.TryParse(q.Fuente1.Texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx);
                while (lista.Count <= idx) lista.Add("ENT");
                lista[idx] = q.Destino.Tipo ?? "ENT";
            }

            private void MarcarSiGlobal(OperandoIntermedio op, Simbolo procActual, RegionMemoria regionPrincipal)
            {
                if (op == null || op.Simbolo == null || op.Simbolo.Clase == "FUNCION") return;
                Simbolo s = op.Simbolo;
                if (globales.ContainsKey(s)) return;

                bool esGlobal =
                    procActual == null ||
                    (regionPrincipal != null && s.Region == regionPrincipal) ||
                    s.Region == null ||
                    (procActual.Region != null && s.Region != procActual.Region);

                if (esGlobal)
                {
                    string nombre = "g_" + s.Numero.ToString(CultureInfo.InvariantCulture) + "_" + Sanitizar(s.Nombre);
                    globales[s] = nombre;
                    listaGlobales.Add(s);
                }
            }

            private void RegistrarLiterales(OperandoIntermedio op)
            {
                if (op == null || op.Simbolo != null || op.EsTemporal) return;
                if (op.Tipo == "TXT")
                {
                    ObtenerEtiquetaCadena(DesescaparCadena(op.Texto));
                }
                else if (op.Tipo == "DEC")
                {
                    double val;
                    if (double.TryParse(op.Texto, NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                    {
                        ObtenerEtiquetaDecimal(val);
                    }
                }
            }

            private void PrepararMarco(Procedimiento proc)
            {
                int siguienteOffset = 8;

                int AsignarSimboloLocal(Simbolo s)
                {
                    if (s == null || s.Clase == "FUNCION" || globales.ContainsKey(s)) return 0;
                    int off;
                    if (!proc.SlotsSimbolos.TryGetValue(s.Numero, out off))
                    {
                        off = siguienteOffset;
                        siguienteOffset += 8;
                        proc.SlotsSimbolos[s.Numero] = off;
                    }
                    return off;
                }

                int AsignarNombreLocal(string nombre)
                {
                    if (string.IsNullOrEmpty(nombre)) return 0;
                    int off;
                    if (!proc.SlotsLocales.TryGetValue(nombre, out off))
                    {
                        off = siguienteOffset;
                        siguienteOffset += 8;
                        proc.SlotsLocales[nombre] = off;
                    }
                    return off;
                }

                foreach (var p in proc.Parametros)
                {
                    if (p.Destino != null)
                    {
                        if (p.Destino.Simbolo != null) AsignarSimboloLocal(p.Destino.Simbolo);
                        else AsignarNombreLocal(p.Destino.Texto);
                    }
                }

                int argsSeguidos = 0;
                foreach (var q in proc.Instrucciones)
                {
                    if (q.Operacion == "ARGUMENTO")
                    {
                        argsSeguidos++;
                        if (argsSeguidos > proc.MaxArgumentosLlamada) proc.MaxArgumentosLlamada = argsSeguidos;
                    }
                    else
                    {
                        argsSeguidos = 0;
                    }

                    foreach (var op in new[] { q.Destino, q.Fuente1, q.Fuente2 })
                    {
                        if (op == null || op.Tipo == "ETIQUETA") continue;
                        if (op.Simbolo != null) AsignarSimboloLocal(op.Simbolo);
                        else if (op.EsTemporal) AsignarNombreLocal(op.Texto);
                    }
                }

                proc.ScratchTxt1 = siguienteOffset;
                siguienteOffset += 8;

                int localsBytes = siguienteOffset - 8;
                int outgoingBytes = Math.Max(4, proc.MaxArgumentosLlamada) * 8;
                int total = localsBytes + outgoingBytes;
                proc.FrameSize = ((total + 15) / 16) * 16;
                if (proc.FrameSize < 32) proc.FrameSize = 32;
            }

            private void EmitirProcedimiento(Procedimiento proc)
            {
                cuerpo.Append(proc.EtiquetaAsm).AppendLine(":");
                cuerpo.AppendLine("    push rbp");
                cuerpo.AppendLine("    mov rbp, rsp");
                cuerpo.Append("    sub rsp, ").AppendLine(proc.FrameSize.ToString(CultureInfo.InvariantCulture));

                if (proc.Funcion == null)
                {
                    UsarHelper("_rt_init_consola");
                    cuerpo.AppendLine("    call _rt_init_consola");
                }
                else
                {
                    for (int i = 0; i < proc.Parametros.Count; i++)
                    {
                        var p = proc.Parametros[i];
                        if (p.Destino == null) continue;
                        int idx = i;
                        if (p.Fuente1 != null)
                        {
                            int parsed;
                            if (int.TryParse(p.Fuente1.Texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                                idx = parsed;
                        }
                        bool esDec = p.Destino.Tipo == "DEC";
                        string dstMem = ReferenciaOperando(proc, p.Destino);
                        if (idx == 0)
                        {
                            cuerpo.AppendLine(esDec ? "    movsd " + dstMem + ", xmm0" : "    mov " + dstMem + ", rcx");
                        }
                        else if (idx == 1)
                        {
                            cuerpo.AppendLine(esDec ? "    movsd " + dstMem + ", xmm1" : "    mov " + dstMem + ", rdx");
                        }
                        else if (idx == 2)
                        {
                            cuerpo.AppendLine(esDec ? "    movsd " + dstMem + ", xmm2" : "    mov " + dstMem + ", r8");
                        }
                        else if (idx == 3)
                        {
                            cuerpo.AppendLine(esDec ? "    movsd " + dstMem + ", xmm3" : "    mov " + dstMem + ", r9");
                        }
                        else
                        {
                            int callerOff = 48 + (idx - 4) * 8;
                            cuerpo.AppendLine("    mov rax, qword [rbp + " + callerOff.ToString(CultureInfo.InvariantCulture) + "]");
                            cuerpo.AppendLine("    mov " + dstMem + ", rax");
                        }
                    }
                }

                var argsPendientes = new List<Cuadruplo>();
                foreach (var q in proc.Instrucciones)
                {
                    if (q.Operacion == "ARGUMENTO")
                    {
                        argsPendientes.Add(q);
                        continue;
                    }
                    if (q.Operacion == "LLAMAR")
                    {
                        EmitirLlamada(proc, q, argsPendientes);
                        argsPendientes.Clear();
                        continue;
                    }
                    if (argsPendientes.Count > 0)
                    {
                        argsPendientes.Clear();
                    }
                    EmitirInstruccion(proc, q);
                }

                cuerpo.Append(proc.Epilogo).AppendLine(":");
                if (proc.Funcion == null)
                {
                    cuerpo.AppendLine("    xor eax, eax");
                }
                cuerpo.AppendLine("    mov rsp, rbp");
                cuerpo.AppendLine("    pop rbp");
                cuerpo.AppendLine("    ret");
                cuerpo.AppendLine();
            }

            private void EmitirLlamada(Procedimiento proc, Cuadruplo q, List<Cuadruplo> args)
            {
                Simbolo callee = q.Fuente1 != null ? q.Fuente1.Simbolo : null;
                List<string> paramTypes = null;
                if (callee != null) tiposParametrosPorFuncion.TryGetValue(callee, out paramTypes);

                var ordenados = new (int Index, OperandoIntermedio Valor)[args.Count];
                for (int i = 0; i < args.Count; i++)
                {
                    int idx = i;
                    if (args[i].Destino != null)
                    {
                        int parsed;
                        if (int.TryParse(args[i].Destino.Texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                            idx = parsed;
                    }
                    ordenados[i] = (idx, args[i].Fuente1);
                }

                foreach (var arg in ordenados)
                {
                    if (arg.Index < 4) continue;
                    string tipoParam = (paramTypes != null && arg.Index < paramTypes.Count)
                        ? paramTypes[arg.Index]
                        : (arg.Valor != null ? arg.Valor.Tipo : "ENT");
                    int rspOff = 32 + (arg.Index - 4) * 8;
                    if (tipoParam == "DEC")
                    {
                        CargarDecimal(proc, arg.Valor, "xmm0");
                        cuerpo.AppendLine("    movsd qword [rsp + " + rspOff.ToString(CultureInfo.InvariantCulture) + "], xmm0");
                    }
                    else
                    {
                        CargarEntero(proc, arg.Valor, "rax");
                        cuerpo.AppendLine("    mov qword [rsp + " + rspOff.ToString(CultureInfo.InvariantCulture) + "], rax");
                    }
                }

                foreach (var arg in ordenados)
                {
                    if (arg.Index >= 4) continue;
                    string tipoParam = (paramTypes != null && arg.Index < paramTypes.Count)
                        ? paramTypes[arg.Index]
                        : (arg.Valor != null ? arg.Valor.Tipo : "ENT");

                    if (tipoParam == "DEC")
                    {
                        string xmm = "xmm" + arg.Index.ToString(CultureInfo.InvariantCulture);
                        CargarDecimal(proc, arg.Valor, xmm);
                    }
                    else
                    {
                        string reg = arg.Index == 0 ? "rcx" : (arg.Index == 1 ? "rdx" : (arg.Index == 2 ? "r8" : "r9"));
                        CargarEntero(proc, arg.Valor, reg);
                    }
                }

                string target = callee != null ? NombreFuncionAsm(callee) : ("fn_" + Sanitizar(q.Fuente1?.Texto));
                cuerpo.Append("    call ").AppendLine(target);

                if (q.Destino != null)
                {
                    if (q.Destino.Tipo == "DEC") GuardarDecimal(proc, q.Destino, "xmm0");
                    else GuardarEntero(proc, q.Destino, "rax");
                }
            }

            private void EmitirInstruccion(Procedimiento proc, Cuadruplo q)
            {
                string op = q.Operacion;
                switch (op)
                {
                    case "ETIQUETA":
                        cuerpo.Append(NombreEtiqueta(q.Destino)).AppendLine(":");
                        return;
                    case "SALTO":
                        cuerpo.Append("    jmp ").AppendLine(NombreEtiqueta(q.Destino));
                        return;
                    case "SALTO_FALSO":
                        CargarEntero(proc, q.Fuente1, "rax");
                        cuerpo.AppendLine("    test rax, rax");
                        cuerpo.Append("    jz ").AppendLine(NombreEtiqueta(q.Destino));
                        return;
                    case "=":
                        if (q.Destino != null && q.Destino.Tipo == "DEC")
                        {
                            CargarDecimal(proc, q.Fuente1, "xmm0");
                            GuardarDecimal(proc, q.Destino, "xmm0");
                        }
                        else
                        {
                            CargarEntero(proc, q.Fuente1, "rax");
                            GuardarEntero(proc, q.Destino, "rax");
                        }
                        return;
                    case "+":
                        if (q.TipoResultado == "TXT")
                        {
                            string slot1 = "qword [rbp - " + proc.ScratchTxt1.ToString(CultureInfo.InvariantCulture) + "]";
                            ConvertirATxtEnRax(proc, q.Fuente1);
                            cuerpo.AppendLine("    mov " + slot1 + ", rax");
                            ConvertirATxtEnRax(proc, q.Fuente2);
                            cuerpo.AppendLine("    mov rdx, rax");
                            cuerpo.AppendLine("    mov rcx, " + slot1);
                            UsarHelper("_rt_txt_concat");
                            cuerpo.AppendLine("    call _rt_txt_concat");
                            GuardarEntero(proc, q.Destino, "rax");
                        }
                        else if (q.TipoResultado == "DEC")
                        {
                            CargarDecimal(proc, q.Fuente1, "xmm0");
                            CargarDecimal(proc, q.Fuente2, "xmm1");
                            cuerpo.AppendLine("    addsd xmm0, xmm1");
                            GuardarDecimal(proc, q.Destino, "xmm0");
                        }
                        else
                        {
                            CargarEntero(proc, q.Fuente1, "rax");
                            CargarEntero(proc, q.Fuente2, "r10");
                            cuerpo.AppendLine("    add rax, r10");
                            GuardarEntero(proc, q.Destino, "rax");
                        }
                        return;
                    case "-":
                    case "*":
                    case "/":
                        if (q.TipoResultado == "DEC")
                        {
                            CargarDecimal(proc, q.Fuente1, "xmm0");
                            CargarDecimal(proc, q.Fuente2, "xmm1");
                            string ins = op == "-" ? "subsd" : (op == "*" ? "mulsd" : "divsd");
                            cuerpo.AppendLine("    " + ins + " xmm0, xmm1");
                            GuardarDecimal(proc, q.Destino, "xmm0");
                        }
                        else
                        {
                            CargarEntero(proc, q.Fuente1, "rax");
                            CargarEntero(proc, q.Fuente2, "r10");
                            if (op == "-") cuerpo.AppendLine("    sub rax, r10");
                            else if (op == "*") cuerpo.AppendLine("    imul rax, r10");
                            else
                            {
                                cuerpo.AppendLine("    cqo");
                                cuerpo.AppendLine("    idiv r10");
                            }
                            GuardarEntero(proc, q.Destino, "rax");
                        }
                        return;
                    case "^":
                        if (q.TipoResultado == "DEC")
                        {
                            CargarDecimal(proc, q.Fuente1, "xmm0");
                            CargarDecimal(proc, q.Fuente2, "xmm1");
                            UsarExterno("pow");
                            cuerpo.AppendLine("    call pow");
                            GuardarDecimal(proc, q.Destino, "xmm0");
                        }
                        else
                        {
                            CargarEntero(proc, q.Fuente1, "rcx");
                            CargarEntero(proc, q.Fuente2, "rdx");
                            UsarHelper("_rt_pow_ent");
                            cuerpo.AppendLine("    call _rt_pow_ent");
                            GuardarEntero(proc, q.Destino, "rax");
                        }
                        return;
                    case "==":
                    case "<>":
                    case "<":
                    case ">":
                    case "<=":
                    case ">=":
                        EmitirComparacion(proc, q);
                        return;
                    case "&&":
                    case "||":
                        CargarEntero(proc, q.Fuente1, "rax");
                        cuerpo.AppendLine("    test rax, rax");
                        cuerpo.AppendLine("    setne al");
                        CargarEntero(proc, q.Fuente2, "r10");
                        cuerpo.AppendLine("    test r10, r10");
                        cuerpo.AppendLine("    setne r10b");
                        cuerpo.AppendLine(op == "&&" ? "    and al, r10b" : "    or al, r10b");
                        cuerpo.AppendLine("    movzx rax, al");
                        GuardarEntero(proc, q.Destino, "rax");
                        return;
                    case "!":
                        CargarEntero(proc, q.Fuente1, "rax");
                        cuerpo.AppendLine("    test rax, rax");
                        cuerpo.AppendLine("    sete al");
                        cuerpo.AppendLine("    movzx rax, al");
                        GuardarEntero(proc, q.Destino, "rax");
                        return;
                    case "RETORNO":
                        if (q.Fuente1 != null)
                        {
                            bool retDec = proc.Funcion != null && proc.Funcion.Tipo == "DEC";
                            if (retDec) CargarDecimal(proc, q.Fuente1, "xmm0");
                            else CargarEntero(proc, q.Fuente1, "rax");
                        }
                        cuerpo.Append("    jmp ").AppendLine(proc.Epilogo);
                        return;
                    case "IMP":
                        if (q.Fuente1 == null) return;
                        switch (q.Fuente1.Tipo)
                        {
                            case "DEC":
                                CargarDecimal(proc, q.Fuente1, "xmm0");
                                UsarHelper("_rt_imp_dec");
                                cuerpo.AppendLine("    call _rt_imp_dec");
                                break;
                            case "BOOL":
                                CargarEntero(proc, q.Fuente1, "rcx");
                                UsarHelper("_rt_imp_bool");
                                cuerpo.AppendLine("    call _rt_imp_bool");
                                break;
                            case "CAR":
                                CargarEntero(proc, q.Fuente1, "rcx");
                                UsarHelper("_rt_imp_car");
                                cuerpo.AppendLine("    call _rt_imp_car");
                                break;
                            case "TXT":
                                CargarEntero(proc, q.Fuente1, "rcx");
                                UsarHelper("_rt_imp_txt");
                                cuerpo.AppendLine("    call _rt_imp_txt");
                                break;
                            default:
                                CargarEntero(proc, q.Fuente1, "rcx");
                                UsarHelper("_rt_imp_ent");
                                cuerpo.AppendLine("    call _rt_imp_ent");
                                break;
                        }
                        return;
                    case "LEER":
                        if (q.Destino == null) return;
                        switch (q.Destino.Tipo)
                        {
                            case "DEC":
                                UsarHelper("_rt_leer_dec");
                                cuerpo.AppendLine("    call _rt_leer_dec");
                                GuardarDecimal(proc, q.Destino, "xmm0");
                                break;
                            case "BOOL":
                                UsarHelper("_rt_leer_bool");
                                cuerpo.AppendLine("    call _rt_leer_bool");
                                GuardarEntero(proc, q.Destino, "rax");
                                break;
                            case "CAR":
                                UsarHelper("_rt_leer_car");
                                cuerpo.AppendLine("    call _rt_leer_car");
                                GuardarEntero(proc, q.Destino, "rax");
                                break;
                            case "TXT":
                                UsarHelper("_rt_leer_txt");
                                cuerpo.AppendLine("    call _rt_leer_txt");
                                GuardarEntero(proc, q.Destino, "rax");
                                break;
                            default:
                                UsarHelper("_rt_leer_ent");
                                cuerpo.AppendLine("    call _rt_leer_ent");
                                GuardarEntero(proc, q.Destino, "rax");
                                break;
                        }
                        return;
                    case "LIMP":
                        UsarHelper("_rt_limp");
                        cuerpo.AppendLine("    call _rt_limp");
                        return;
                    case "TECL":
                        UsarHelper("_rt_tecl");
                        cuerpo.AppendLine("    call _rt_tecl");
                        return;
                    case "FONCOL":
                        CargarEntero(proc, q.Fuente1, "rcx");
                        UsarHelper("_rt_foncol");
                        cuerpo.AppendLine("    call _rt_foncol");
                        return;
                    case "TXTCOL":
                        CargarEntero(proc, q.Fuente1, "rcx");
                        UsarHelper("_rt_txtcol");
                        cuerpo.AppendLine("    call _rt_txtcol");
                        return;
                    case "SLTLN":
                        CargarEntero(proc, q.Fuente1, "rcx");
                        UsarHelper("_rt_sltln");
                        cuerpo.AppendLine("    call _rt_sltln");
                        return;
                    case "POS":
                        CargarEntero(proc, q.Fuente1, "rcx");
                        CargarEntero(proc, q.Fuente2, "rdx");
                        UsarHelper("_rt_pos");
                        cuerpo.AppendLine("    call _rt_pos");
                        return;
                    case "IMPREP":
                        {
                            string slot1 = "qword [rbp - " + proc.ScratchTxt1.ToString(CultureInfo.InvariantCulture) + "]";
                            ConvertirATxtEnRax(proc, q.Fuente1);
                            cuerpo.AppendLine("    mov " + slot1 + ", rax");
                            CargarEntero(proc, q.Fuente2, "rdx");
                            cuerpo.AppendLine("    mov rcx, " + slot1);
                            UsarHelper("_rt_imprep");
                            cuerpo.AppendLine("    call _rt_imprep");
                            return;
                        }
                    default:
                        throw new InvalidOperationException("Operación no soportada para ensamblador x86-64: " + op);
                }
            }

            private void EmitirComparacion(Procedimiento proc, Cuadruplo q)
            {
                string op = q.Operacion;
                bool esTxt = (q.Fuente1 != null && q.Fuente1.Tipo == "TXT") || (q.Fuente2 != null && q.Fuente2.Tipo == "TXT");
                bool esDec = (q.Fuente1 != null && q.Fuente1.Tipo == "DEC") || (q.Fuente2 != null && q.Fuente2.Tipo == "DEC");

                if (esTxt)
                {
                    CargarEntero(proc, q.Fuente1, "rcx");
                    CargarEntero(proc, q.Fuente2, "rdx");
                    UsarHelper("_rt_txt_cmp");
                    cuerpo.AppendLine("    call _rt_txt_cmp");
                    cuerpo.AppendLine("    cmp rax, 0");
                    cuerpo.AppendLine("    " + SetCcSigned(op) + " al");
                }
                else if (esDec)
                {
                    CargarDecimal(proc, q.Fuente1, "xmm0");
                    CargarDecimal(proc, q.Fuente2, "xmm1");
                    cuerpo.AppendLine("    ucomisd xmm0, xmm1");
                    if (op == "==")
                    {
                        cuerpo.AppendLine("    sete al");
                        cuerpo.AppendLine("    setnp r10b");
                        cuerpo.AppendLine("    and al, r10b");
                    }
                    else if (op == "<>")
                    {
                        cuerpo.AppendLine("    setne al");
                        cuerpo.AppendLine("    setp r10b");
                        cuerpo.AppendLine("    or al, r10b");
                    }
                    else
                    {
                        string cc = op == "<" ? "setb" : (op == "<=" ? "setbe" : (op == ">" ? "seta" : "setae"));
                        cuerpo.AppendLine("    " + cc + " al");
                    }
                }
                else
                {
                    CargarEntero(proc, q.Fuente1, "rax");
                    CargarEntero(proc, q.Fuente2, "r10");
                    cuerpo.AppendLine("    cmp rax, r10");
                    cuerpo.AppendLine("    " + SetCcSigned(op) + " al");
                }
                cuerpo.AppendLine("    movzx rax, al");
                GuardarEntero(proc, q.Destino, "rax");
            }

            private static string SetCcSigned(string op)
            {
                switch (op)
                {
                    case "==": return "sete";
                    case "<>": return "setne";
                    case "<": return "setl";
                    case "<=": return "setle";
                    case ">": return "setg";
                    case ">=": return "setge";
                    default: throw new InvalidOperationException("Comparación inválida: " + op);
                }
            }

            private void ConvertirATxtEnRax(Procedimiento proc, OperandoIntermedio op)
            {
                if (op == null)
                {
                    cuerpo.AppendLine("    lea rax, [" + ObtenerEtiquetaCadena("") + "]");
                    return;
                }
                switch (op.Tipo)
                {
                    case "TXT":
                        CargarEntero(proc, op, "rax");
                        break;
                    case "DEC":
                        CargarDecimal(proc, op, "xmm0");
                        UsarHelper("_rt_dec_a_txt");
                        cuerpo.AppendLine("    call _rt_dec_a_txt");
                        break;
                    case "BOOL":
                        CargarEntero(proc, op, "rcx");
                        UsarHelper("_rt_bool_a_txt");
                        cuerpo.AppendLine("    call _rt_bool_a_txt");
                        break;
                    case "CAR":
                        CargarEntero(proc, op, "rcx");
                        UsarHelper("_rt_car_a_txt");
                        cuerpo.AppendLine("    call _rt_car_a_txt");
                        break;
                    default:
                        CargarEntero(proc, op, "rcx");
                        UsarHelper("_rt_ent_a_txt");
                        cuerpo.AppendLine("    call _rt_ent_a_txt");
                        break;
                }
            }

            private void CargarEntero(Procedimiento proc, OperandoIntermedio op, string reg)
            {
                if (op == null)
                {
                    cuerpo.AppendLine("    xor " + reg + ", " + reg);
                    return;
                }
                if (op.Simbolo != null || op.EsTemporal)
                {
                    cuerpo.AppendLine("    mov " + reg + ", " + ReferenciaOperando(proc, op));
                    return;
                }
                if (op.Tipo == "TXT")
                {
                    string lbl = ObtenerEtiquetaCadena(DesescaparCadena(op.Texto));
                    cuerpo.AppendLine("    lea " + reg + ", [" + lbl + "]");
                    return;
                }
                if (op.Tipo == "BOOL")
                {
                    long val = ParsearBool(op.Texto) ? 1L : 0L;
                    if (val == 0) cuerpo.AppendLine("    xor " + reg + ", " + reg);
                    else cuerpo.AppendLine("    mov " + reg + ", 1");
                    return;
                }
                if (op.Tipo == "CAR")
                {
                    long ch = ParsearCaracter(op.Texto);
                    cuerpo.AppendLine("    mov " + reg + ", " + ch.ToString(CultureInfo.InvariantCulture));
                    return;
                }
                long num;
                if (!long.TryParse(op.Texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out num))
                {
                    double d;
                    num = double.TryParse(op.Texto, NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                        ? (long)d : 0L;
                }
                if (num == 0) cuerpo.AppendLine("    xor " + reg + ", " + reg);
                else cuerpo.AppendLine("    mov " + reg + ", " + num.ToString(CultureInfo.InvariantCulture));
            }

            private void CargarDecimal(Procedimiento proc, OperandoIntermedio op, string xmm)
            {
                if (op == null)
                {
                    cuerpo.AppendLine("    pxor " + xmm + ", " + xmm);
                    return;
                }
                if (op.Simbolo != null || op.EsTemporal)
                {
                    if (op.Tipo == "DEC")
                    {
                        cuerpo.AppendLine("    movsd " + xmm + ", " + ReferenciaOperando(proc, op));
                    }
                    else
                    {
                        cuerpo.AppendLine("    mov rax, " + ReferenciaOperando(proc, op));
                        cuerpo.AppendLine("    cvtsi2sd " + xmm + ", rax");
                    }
                    return;
                }
                if (op.Tipo == "DEC")
                {
                    double d = double.Parse(op.Texto, CultureInfo.InvariantCulture);
                    string lbl = ObtenerEtiquetaDecimal(d);
                    cuerpo.AppendLine("    movsd " + xmm + ", [" + lbl + "]");
                    return;
                }
                CargarEntero(proc, op, "rax");
                cuerpo.AppendLine("    cvtsi2sd " + xmm + ", rax");
            }

            private void GuardarEntero(Procedimiento proc, OperandoIntermedio op, string reg)
            {
                if (op == null) return;
                cuerpo.AppendLine("    mov " + ReferenciaOperando(proc, op) + ", " + reg);
            }

            private void GuardarDecimal(Procedimiento proc, OperandoIntermedio op, string xmm)
            {
                if (op == null) return;
                cuerpo.AppendLine("    movsd " + ReferenciaOperando(proc, op) + ", " + xmm);
            }

            private string ReferenciaOperando(Procedimiento proc, OperandoIntermedio op)
            {
                if (op.Simbolo != null)
                {
                    string g;
                    if (globales.TryGetValue(op.Simbolo, out g))
                        return "qword [" + g + "]";
                    int off;
                    if (proc.SlotsSimbolos.TryGetValue(op.Simbolo.Numero, out off))
                        return "qword [rbp - " + off.ToString(CultureInfo.InvariantCulture) + "]";
                    throw new InvalidOperationException("Símbolo sin almacenamiento asignado: " + op.Simbolo.Nombre);
                }
                if (op.EsTemporal)
                {
                    int off;
                    if (proc.SlotsLocales.TryGetValue(op.Texto, out off))
                        return "qword [rbp - " + off.ToString(CultureInfo.InvariantCulture) + "]";
                    throw new InvalidOperationException("Temporal sin almacenamiento asignado: " + op.Texto);
                }
                throw new InvalidOperationException("El operando no tiene ubicación modificable: " + op.Texto);
            }

            private string ObtenerEtiquetaCadena(string texto)
            {
                string lbl;
                if (!cadenas.TryGetValue(texto, out lbl))
                {
                    lbl = "str_" + listaCadenas.Count.ToString(CultureInfo.InvariantCulture);
                    cadenas[texto] = lbl;
                    listaCadenas.Add((lbl, Encoding.UTF8.GetBytes(texto)));
                }
                return lbl;
            }

            private string ObtenerEtiquetaDecimal(double valor)
            {
                long bits = BitConverter.DoubleToInt64Bits(valor);
                string lbl;
                if (!decimales.TryGetValue(bits, out lbl))
                {
                    lbl = "dbl_" + listaDecimales.Count.ToString(CultureInfo.InvariantCulture);
                    decimales[bits] = lbl;
                    listaDecimales.Add((lbl, bits));
                }
                return lbl;
            }

            private static string NombreEtiqueta(OperandoIntermedio op)
            {
                return "_lbl_" + Sanitizar(op != null ? op.Texto : "anon");
            }

            private static string NombreFuncionAsm(Simbolo fn)
            {
                return "fn_" + fn.Numero.ToString(CultureInfo.InvariantCulture) + "_" + Sanitizar(fn.Nombre);
            }

            private static string Sanitizar(string texto)
            {
                if (string.IsNullOrEmpty(texto)) return "x";
                var sb = new StringBuilder(texto.Length);
                foreach (char c in texto)
                {
                    sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
                }
                return sb.ToString();
            }

            private static bool ParsearBool(string texto)
            {
                if (string.IsNullOrWhiteSpace(texto)) return false;
                string t = texto.Trim().ToUpperInvariant();
                return t == "VDD" || t == "VERD" || t == "VERDADERO" || t == "TRUE" || t == "1";
            }

            private static long ParsearCaracter(string texto)
            {
                if (string.IsNullOrEmpty(texto)) return 0;
                string interior = texto.Length >= 2 && texto[0] == '\'' && texto[texto.Length - 1] == '\''
                    ? texto.Substring(1, texto.Length - 2)
                    : texto;
                if (interior.Length == 0) return 0;
                if (interior[0] == '\\' && interior.Length >= 2)
                {
                    switch (interior[1])
                    {
                        case 'n': return '\n';
                        case 'r': return '\r';
                        case 't': return '\t';
                        case '\\': return '\\';
                        case '\'': return '\'';
                        case '0': return 0;
                    }
                }
                return interior[0];
            }

            private static string DesescaparCadena(string texto)
            {
                if (string.IsNullOrEmpty(texto)) return "";
                string interior = texto.Length >= 2 && texto[0] == '"' && texto[texto.Length - 1] == '"'
                    ? texto.Substring(1, texto.Length - 2)
                    : texto;
                var sb = new StringBuilder(interior.Length);
                for (int i = 0; i < interior.Length; i++)
                {
                    if (interior[i] == '\\' && i + 1 < interior.Length)
                    {
                        char next = interior[++i];
                        switch (next)
                        {
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case '\\': sb.Append('\\'); break;
                            case '"': sb.Append('"'); break;
                            default: sb.Append(next); break;
                        }
                    }
                    else
                    {
                        sb.Append(interior[i]);
                    }
                }
                return sb.ToString();
            }

            private void EmitirDatosRuntime(StringBuilder asm)
            {
                if (datosRtSet.Contains("_fmt_ent")) asm.AppendLine("    _fmt_ent db \"%lld\", 10, 0");
                if (datosRtSet.Contains("_fmt_dec")) asm.AppendLine("    _fmt_dec db \"%.15g\", 10, 0");
                if (datosRtSet.Contains("_fmt_str")) asm.AppendLine("    _fmt_str db \"%s\", 10, 0");
                if (datosRtSet.Contains("_fmt_car")) asm.AppendLine("    _fmt_car db \"%c\", 10, 0");
                if (datosRtSet.Contains("_fmt_ll"))  asm.AppendLine("    _fmt_ll  db \"%lld\", 0");
                if (datosRtSet.Contains("_fmt_g"))   asm.AppendLine("    _fmt_g   db \"%.15g\", 0");
                if (datosRtSet.Contains("_str_vdd")) asm.AppendLine("    _str_vdd db \"VDD\", 0");
                if (datosRtSet.Contains("_str_fals")) asm.AppendLine("    _str_fals db \"FALS\", 0");
                if (datosRtSet.Contains("_str_vacia")) asm.AppendLine("    _str_vacia db 0");
                if (datosRtSet.Contains("_str_uno")) asm.AppendLine("    _str_uno db \"1\", 0");
                if (datosRtSet.Contains("_str_verd")) asm.AppendLine("    _str_verd db \"VERD\", 0");
                if (datosRtSet.Contains("_str_verdadero")) asm.AppendLine("    _str_verdadero db \"VERDADERO\", 0");
                if (datosRtSet.Contains("_str_true")) asm.AppendLine("    _str_true db \"TRUE\", 0");
                if (datosRtSet.Contains("_str_cero")) asm.AppendLine("    _str_cero db \"0\", 0");
                if (datosRtSet.Contains("_str_ef")) asm.AppendLine("    _str_ef db \"F\", 0");
            }

            private static void EmitirHelper(StringBuilder asm, string nombre)
            {
                switch (nombre)
                {
                    case "_rt_init_consola":
                        asm.AppendLine("_rt_init_consola:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    mov ecx, 65001");
                        asm.AppendLine("    call SetConsoleOutputCP");
                        asm.AppendLine("    mov ecx, 65001");
                        asm.AppendLine("    call SetConsoleCP");
                        asm.AppendLine("    mov ecx, 1");
                        asm.AppendLine("    call __acrt_iob_func");
                        asm.AppendLine("    mov rcx, rax");
                        asm.AppendLine("    xor edx, edx");
                        asm.AppendLine("    mov r8d, 4");
                        asm.AppendLine("    xor r9d, r9d");
                        asm.AppendLine("    call setvbuf");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_imp_ent":
                        asm.AppendLine("_rt_imp_ent:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    mov rdx, rcx");
                        asm.AppendLine("    lea rcx, [_fmt_ent]");
                        asm.AppendLine("    call printf");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_imp_dec":
                        asm.AppendLine("_rt_imp_dec:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    lea rcx, [_fmt_dec]");
                        asm.AppendLine("    movsd xmm1, xmm0");
                        asm.AppendLine("    movq rdx, xmm0");
                        asm.AppendLine("    call printf");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_imp_bool":
                        asm.AppendLine("_rt_imp_bool:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    lea rdx, [_str_vdd]");
                        asm.AppendLine("    lea rax, [_str_fals]");
                        asm.AppendLine("    test rcx, rcx");
                        asm.AppendLine("    cmovz rdx, rax");
                        asm.AppendLine("    lea rcx, [_fmt_str]");
                        asm.AppendLine("    call printf");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_imp_car":
                        asm.AppendLine("_rt_imp_car:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    and rcx, 0xFF");
                        asm.AppendLine("    mov rdx, rcx");
                        asm.AppendLine("    lea rcx, [_fmt_car]");
                        asm.AppendLine("    call printf");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_imp_txt":
                        asm.AppendLine("_rt_imp_txt:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("    test rcx, rcx");
                        asm.AppendLine("    cmovz rcx, rax");
                        asm.AppendLine("    mov rdx, rcx");
                        asm.AppendLine("    lea rcx, [_fmt_str]");
                        asm.AppendLine("    call printf");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_leer_linea":
                        asm.AppendLine("_rt_leer_linea:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    push r12");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    mov rbx, rcx");
                        asm.AppendLine("    mov r12, rdx");
                        asm.AppendLine("    xor ecx, ecx");
                        asm.AppendLine("    call __acrt_iob_func");
                        asm.AppendLine("    mov rcx, rbx");
                        asm.AppendLine("    mov rdx, r12");
                        asm.AppendLine("    mov r8, rax");
                        asm.AppendLine("    call fgets");
                        asm.AppendLine("    test rax, rax");
                        asm.AppendLine("    jz _rt_leer_linea_eof");
                        asm.AppendLine("    mov rcx, rbx");
                        asm.AppendLine("    call strlen");
                        asm.AppendLine("_rt_leer_linea_trim:");
                        asm.AppendLine("    test rax, rax");
                        asm.AppendLine("    jz _rt_leer_linea_ok");
                        asm.AppendLine("    movzx ecx, byte [rbx + rax - 1]");
                        asm.AppendLine("    cmp cl, 10");
                        asm.AppendLine("    je _rt_leer_linea_cut");
                        asm.AppendLine("    cmp cl, 13");
                        asm.AppendLine("    jne _rt_leer_linea_ok");
                        asm.AppendLine("_rt_leer_linea_cut:");
                        asm.AppendLine("    dec rax");
                        asm.AppendLine("    mov byte [rbx + rax], 0");
                        asm.AppendLine("    jmp _rt_leer_linea_trim");
                        asm.AppendLine("_rt_leer_linea_ok:");
                        asm.AppendLine("    mov eax, 1");
                        asm.AppendLine("    jmp _rt_leer_linea_ret");
                        asm.AppendLine("_rt_leer_linea_eof:");
                        asm.AppendLine("    mov byte [rbx], 0");
                        asm.AppendLine("    xor eax, eax");
                        asm.AppendLine("_rt_leer_linea_ret:");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    pop r12");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_leer_ent":
                        asm.AppendLine("_rt_leer_ent:");
                        asm.AppendLine("    push rbp");
                        asm.AppendLine("    mov rbp, rsp");
                        asm.AppendLine("    sub rsp, 288");
                        asm.AppendLine("    lea rcx, [rbp - 256]");
                        asm.AppendLine("    mov rdx, 256");
                        asm.AppendLine("    call _rt_leer_linea");
                        asm.AppendLine("    lea rcx, [rbp - 256]");
                        asm.AppendLine("    xor edx, edx");
                        asm.AppendLine("    mov r8d, 10");
                        asm.AppendLine("    call strtoll");
                        asm.AppendLine("    mov rsp, rbp");
                        asm.AppendLine("    pop rbp");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_leer_dec":
                        asm.AppendLine("_rt_leer_dec:");
                        asm.AppendLine("    push rbp");
                        asm.AppendLine("    mov rbp, rsp");
                        asm.AppendLine("    sub rsp, 288");
                        asm.AppendLine("    lea rcx, [rbp - 256]");
                        asm.AppendLine("    mov rdx, 256");
                        asm.AppendLine("    call _rt_leer_linea");
                        asm.AppendLine("    lea rcx, [rbp - 256]");
                        asm.AppendLine("    xor edx, edx");
                        asm.AppendLine("    call strtod");
                        asm.AppendLine("    mov rsp, rbp");
                        asm.AppendLine("    pop rbp");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_leer_car":
                        asm.AppendLine("_rt_leer_car:");
                        asm.AppendLine("    push rbp");
                        asm.AppendLine("    mov rbp, rsp");
                        asm.AppendLine("    sub rsp, 288");
                        asm.AppendLine("    lea rcx, [rbp - 256]");
                        asm.AppendLine("    mov rdx, 256");
                        asm.AppendLine("    call _rt_leer_linea");
                        asm.AppendLine("    movzx rax, byte [rbp - 256]");
                        asm.AppendLine("    mov rsp, rbp");
                        asm.AppendLine("    pop rbp");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_leer_txt":
                        asm.AppendLine("_rt_leer_txt:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    push r12");
                        asm.AppendLine("    push rbp");
                        asm.AppendLine("    mov rbp, rsp");
                        asm.AppendLine("    sub rsp, 4128");
                        asm.AppendLine("    lea rcx, [rbp - 4096]");
                        asm.AppendLine("    mov rdx, 4096");
                        asm.AppendLine("    call _rt_leer_linea");
                        asm.AppendLine("    lea rcx, [rbp - 4096]");
                        asm.AppendLine("    call strlen");
                        asm.AppendLine("    mov rbx, rax");
                        asm.AppendLine("    lea rcx, [rbx + 1]");
                        asm.AppendLine("    call malloc");
                        asm.AppendLine("    test rax, rax");
                        asm.AppendLine("    jz _rt_leer_txt_null");
                        asm.AppendLine("    mov r12, rax");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    lea rdx, [rbp - 4096]");
                        asm.AppendLine("    lea r8, [rbx + 1]");
                        asm.AppendLine("    call memcpy");
                        asm.AppendLine("    mov rax, r12");
                        asm.AppendLine("    jmp _rt_leer_txt_ret");
                        asm.AppendLine("_rt_leer_txt_null:");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("_rt_leer_txt_ret:");
                        asm.AppendLine("    mov rsp, rbp");
                        asm.AppendLine("    pop rbp");
                        asm.AppendLine("    pop r12");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_leer_bool":
                        asm.AppendLine("_rt_leer_bool:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    push r12");
                        asm.AppendLine("    push rbp");
                        asm.AppendLine("    mov rbp, rsp");
                        asm.AppendLine("    sub rsp, 288");
                        asm.AppendLine("    lea rcx, [rbp - 256]");
                        asm.AppendLine("    mov rdx, 256");
                        asm.AppendLine("    call _rt_leer_linea");
                        asm.AppendLine("    lea rbx, [rbp - 256]");
                        asm.AppendLine("_rt_lb_skip:");
                        asm.AppendLine("    movzx eax, byte [rbx]");
                        asm.AppendLine("    test al, al");
                        asm.AppendLine("    jz _rt_lb_false");
                        asm.AppendLine("    cmp al, 32");
                        asm.AppendLine("    ja _rt_lb_len");
                        asm.AppendLine("    inc rbx");
                        asm.AppendLine("    jmp _rt_lb_skip");
                        asm.AppendLine("_rt_lb_len:");
                        asm.AppendLine("    mov rcx, rbx");
                        asm.AppendLine("    call strlen");
                        asm.AppendLine("    mov r12, rax");
                        asm.AppendLine("_rt_lb_trim:");
                        asm.AppendLine("    test r12, r12");
                        asm.AppendLine("    jz _rt_lb_false");
                        asm.AppendLine("    cmp byte [rbx + r12 - 1], 32");
                        asm.AppendLine("    ja _rt_lb_upper_init");
                        asm.AppendLine("    dec r12");
                        asm.AppendLine("    mov byte [rbx + r12], 0");
                        asm.AppendLine("    jmp _rt_lb_trim");
                        asm.AppendLine("_rt_lb_upper_init:");
                        asm.AppendLine("    xor rcx, rcx");
                        asm.AppendLine("_rt_lb_upper:");
                        asm.AppendLine("    cmp rcx, r12");
                        asm.AppendLine("    jae _rt_lb_cmp");
                        asm.AppendLine("    mov al, byte [rbx + rcx]");
                        asm.AppendLine("    cmp al, 97");
                        asm.AppendLine("    jb _rt_lb_next");
                        asm.AppendLine("    cmp al, 122");
                        asm.AppendLine("    ja _rt_lb_next");
                        asm.AppendLine("    sub al, 32");
                        asm.AppendLine("    mov byte [rbx + rcx], al");
                        asm.AppendLine("_rt_lb_next:");
                        asm.AppendLine("    inc rcx");
                        asm.AppendLine("    jmp _rt_lb_upper");
                        asm.AppendLine("_rt_lb_cmp:");
                        foreach (string lbl in new[] { "_str_uno", "_str_vdd", "_str_verd", "_str_verdadero", "_str_true" })
                        {
                            asm.AppendLine("    mov rcx, rbx");
                            asm.AppendLine("    lea rdx, [" + lbl + "]");
                            asm.AppendLine("    call strcmp");
                            asm.AppendLine("    test eax, eax");
                            asm.AppendLine("    jz _rt_lb_true");
                        }
                        asm.AppendLine("_rt_lb_false:");
                        asm.AppendLine("    xor eax, eax");
                        asm.AppendLine("    jmp _rt_lb_ret");
                        asm.AppendLine("_rt_lb_true:");
                        asm.AppendLine("    mov rax, 1");
                        asm.AppendLine("_rt_lb_ret:");
                        asm.AppendLine("    mov rsp, rbp");
                        asm.AppendLine("    pop rbp");
                        asm.AppendLine("    pop r12");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_ent_a_txt":
                        asm.AppendLine("_rt_ent_a_txt:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    sub rsp, 32");
                        asm.AppendLine("    mov rbx, rcx");
                        asm.AppendLine("    mov rcx, 32");
                        asm.AppendLine("    call malloc");
                        asm.AppendLine("    test rax, rax");
                        asm.AppendLine("    jz _rt_ent_a_txt_null");
                        asm.AppendLine("    mov r9, rbx");
                        asm.AppendLine("    mov rbx, rax");
                        asm.AppendLine("    mov rcx, rax");
                        asm.AppendLine("    mov rdx, 32");
                        asm.AppendLine("    lea r8, [_fmt_ll]");
                        asm.AppendLine("    call snprintf");
                        asm.AppendLine("    mov rax, rbx");
                        asm.AppendLine("    jmp _rt_ent_a_txt_ret");
                        asm.AppendLine("_rt_ent_a_txt_null:");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("_rt_ent_a_txt_ret:");
                        asm.AppendLine("    add rsp, 32");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_dec_a_txt":
                        asm.AppendLine("_rt_dec_a_txt:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    sub rsp, 48");
                        asm.AppendLine("    movsd qword [rsp + 32], xmm0");
                        asm.AppendLine("    mov rcx, 64");
                        asm.AppendLine("    call malloc");
                        asm.AppendLine("    test rax, rax");
                        asm.AppendLine("    jz _rt_dec_a_txt_null");
                        asm.AppendLine("    mov rbx, rax");
                        asm.AppendLine("    movsd xmm3, qword [rsp + 32]");
                        asm.AppendLine("    movq r9, xmm3");
                        asm.AppendLine("    mov rcx, rbx");
                        asm.AppendLine("    mov rdx, 64");
                        asm.AppendLine("    lea r8, [_fmt_g]");
                        asm.AppendLine("    call snprintf");
                        asm.AppendLine("    mov rax, rbx");
                        asm.AppendLine("    jmp _rt_dec_a_txt_ret");
                        asm.AppendLine("_rt_dec_a_txt_null:");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("_rt_dec_a_txt_ret:");
                        asm.AppendLine("    add rsp, 48");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_bool_a_txt":
                        asm.AppendLine("_rt_bool_a_txt:");
                        asm.AppendLine("    lea rax, [_str_vdd]");
                        asm.AppendLine("    lea rdx, [_str_fals]");
                        asm.AppendLine("    test rcx, rcx");
                        asm.AppendLine("    cmovz rax, rdx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_car_a_txt":
                        asm.AppendLine("_rt_car_a_txt:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    sub rsp, 32");
                        asm.AppendLine("    mov bl, cl");
                        asm.AppendLine("    mov rcx, 2");
                        asm.AppendLine("    call malloc");
                        asm.AppendLine("    test rax, rax");
                        asm.AppendLine("    jz _rt_car_a_txt_null");
                        asm.AppendLine("    mov byte [rax], bl");
                        asm.AppendLine("    mov byte [rax + 1], 0");
                        asm.AppendLine("    jmp _rt_car_a_txt_ret");
                        asm.AppendLine("_rt_car_a_txt_null:");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("_rt_car_a_txt_ret:");
                        asm.AppendLine("    add rsp, 32");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_txt_concat":
                        asm.AppendLine("_rt_txt_concat:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    push r12");
                        asm.AppendLine("    push r13");
                        asm.AppendLine("    push r14");
                        asm.AppendLine("    push r15");
                        asm.AppendLine("    sub rsp, 32");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("    test rcx, rcx");
                        asm.AppendLine("    cmovz rcx, rax");
                        asm.AppendLine("    test rdx, rdx");
                        asm.AppendLine("    cmovz rdx, rax");
                        asm.AppendLine("    mov rbx, rcx");
                        asm.AppendLine("    mov r12, rdx");
                        asm.AppendLine("    mov rcx, rbx");
                        asm.AppendLine("    call strlen");
                        asm.AppendLine("    mov r13, rax");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    call strlen");
                        asm.AppendLine("    mov r14, rax");
                        asm.AppendLine("    lea rcx, [r13 + r14 + 1]");
                        asm.AppendLine("    call malloc");
                        asm.AppendLine("    test rax, rax");
                        asm.AppendLine("    jz _rt_txt_concat_null");
                        asm.AppendLine("    mov r15, rax");
                        asm.AppendLine("    mov rcx, r15");
                        asm.AppendLine("    mov rdx, rbx");
                        asm.AppendLine("    mov r8, r13");
                        asm.AppendLine("    call memcpy");
                        asm.AppendLine("    lea rcx, [r15 + r13]");
                        asm.AppendLine("    mov rdx, r12");
                        asm.AppendLine("    lea r8, [r14 + 1]");
                        asm.AppendLine("    call memcpy");
                        asm.AppendLine("    mov rax, r15");
                        asm.AppendLine("    jmp _rt_txt_concat_ret");
                        asm.AppendLine("_rt_txt_concat_null:");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("_rt_txt_concat_ret:");
                        asm.AppendLine("    add rsp, 32");
                        asm.AppendLine("    pop r15");
                        asm.AppendLine("    pop r14");
                        asm.AppendLine("    pop r13");
                        asm.AppendLine("    pop r12");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_txt_cmp":
                        asm.AppendLine("_rt_txt_cmp:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("    test rcx, rcx");
                        asm.AppendLine("    cmovz rcx, rax");
                        asm.AppendLine("    test rdx, rdx");
                        asm.AppendLine("    cmovz rdx, rax");
                        asm.AppendLine("    call strcmp");
                        asm.AppendLine("    movsxd rax, eax");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_pow_ent":
                        asm.AppendLine("_rt_pow_ent:");
                        asm.AppendLine("    xor eax, eax");
                        asm.AppendLine("    test rdx, rdx");
                        asm.AppendLine("    js _rt_pow_ent_ret");
                        asm.AppendLine("    mov rax, 1");
                        asm.AppendLine("_rt_pow_ent_loop:");
                        asm.AppendLine("    test rdx, rdx");
                        asm.AppendLine("    jz _rt_pow_ent_ret");
                        asm.AppendLine("    test rdx, 1");
                        asm.AppendLine("    jz _rt_pow_ent_par");
                        asm.AppendLine("    imul rax, rcx");
                        asm.AppendLine("_rt_pow_ent_par:");
                        asm.AppendLine("    imul rcx, rcx");
                        asm.AppendLine("    shr rdx, 1");
                        asm.AppendLine("    jmp _rt_pow_ent_loop");
                        asm.AppendLine("_rt_pow_ent_ret:");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_limp":
                        asm.AppendLine("_rt_limp:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    push r12");
                        asm.AppendLine("    push r13");
                        asm.AppendLine("    sub rsp, 80");
                        asm.AppendLine("    mov ecx, -11");
                        asm.AppendLine("    call GetStdHandle");
                        asm.AppendLine("    mov r12, rax");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    lea rdx, [rsp + 48]");
                        asm.AppendLine("    call GetConsoleScreenBufferInfo");
                        asm.AppendLine("    test eax, eax");
                        asm.AppendLine("    jz _rt_limp_ret");
                        asm.AppendLine("    movzx ebx, word [rsp + 48]");
                        asm.AppendLine("    movzx eax, word [rsp + 50]");
                        asm.AppendLine("    imul ebx, eax");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    mov dl, 32");
                        asm.AppendLine("    mov r8d, ebx");
                        asm.AppendLine("    xor r9d, r9d");
                        asm.AppendLine("    lea rax, [rsp + 40]");
                        asm.AppendLine("    mov qword [rsp + 32], rax");
                        asm.AppendLine("    call FillConsoleOutputCharacterA");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    movzx edx, word [rsp + 56]");
                        asm.AppendLine("    mov r8d, ebx");
                        asm.AppendLine("    xor r9d, r9d");
                        asm.AppendLine("    lea rax, [rsp + 40]");
                        asm.AppendLine("    mov qword [rsp + 32], rax");
                        asm.AppendLine("    call FillConsoleOutputAttribute");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    xor edx, edx");
                        asm.AppendLine("    call SetConsoleCursorPosition");
                        asm.AppendLine("_rt_limp_ret:");
                        asm.AppendLine("    add rsp, 80");
                        asm.AppendLine("    pop r13");
                        asm.AppendLine("    pop r12");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_tecl":
                        asm.AppendLine("_rt_tecl:");
                        asm.AppendLine("    sub rsp, 40");
                        asm.AppendLine("    xor ecx, ecx");
                        asm.AppendLine("    call _isatty");
                        asm.AppendLine("    test eax, eax");
                        asm.AppendLine("    jz _rt_tecl_getchar");
                        asm.AppendLine("    call _getch");
                        asm.AppendLine("    jmp _rt_tecl_done");
                        asm.AppendLine("_rt_tecl_getchar:");
                        asm.AppendLine("    call getchar");
                        asm.AppendLine("_rt_tecl_done:");
                        asm.AppendLine("    add rsp, 40");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_foncol":
                    case "_rt_txtcol":
                        {
                            bool esFondo = nombre == "_rt_foncol";
                            string defLbl = esFondo ? "_str_cero" : "_str_ef";
                            asm.AppendLine(nombre + ":");
                            asm.AppendLine("    push rbx");
                            asm.AppendLine("    push r12");
                            asm.AppendLine("    push r13");
                            asm.AppendLine("    sub rsp, 64");
                            asm.AppendLine("    lea rax, [" + defLbl + "]");
                            asm.AppendLine("    test rcx, rcx");
                            asm.AppendLine("    cmovz rcx, rax");
                            asm.AppendLine("    mov r13, rcx");
                            asm.AppendLine("    mov ecx, -11");
                            asm.AppendLine("    call GetStdHandle");
                            asm.AppendLine("    mov r12, rax");
                            asm.AppendLine("    mov rcx, r12");
                            asm.AppendLine("    lea rdx, [rsp + 32]");
                            asm.AppendLine("    call GetConsoleScreenBufferInfo");
                            asm.AppendLine("    test eax, eax");
                            asm.AppendLine("    jz " + nombre + "_ret");
                            asm.AppendLine("    mov rcx, r13");
                            asm.AppendLine("    xor edx, edx");
                            asm.AppendLine("    mov r8d, 16");
                            asm.AppendLine("    call strtol");
                            asm.AppendLine("    movzx edx, word [rsp + 40]");
                            if (esFondo)
                            {
                                asm.AppendLine("    and edx, 0x000F");
                                asm.AppendLine("    and eax, 0x0F");
                                asm.AppendLine("    shl eax, 4");
                            }
                            else
                            {
                                asm.AppendLine("    and edx, 0x00F0");
                                asm.AppendLine("    and eax, 0x0F");
                            }
                            asm.AppendLine("    or edx, eax");
                            asm.AppendLine("    mov rcx, r12");
                            asm.AppendLine("    call SetConsoleTextAttribute");
                            asm.AppendLine(nombre + "_ret:");
                            asm.AppendLine("    add rsp, 64");
                            asm.AppendLine("    pop r13");
                            asm.AppendLine("    pop r12");
                            asm.AppendLine("    pop rbx");
                            asm.AppendLine("    ret");
                            asm.AppendLine();
                            break;
                        }

                    case "_rt_pos":
                        asm.AppendLine("_rt_pos:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    push r12");
                        asm.AppendLine("    push r13");
                        asm.AppendLine("    sub rsp, 64");
                        asm.AppendLine("    xor eax, eax");
                        asm.AppendLine("    test rcx, rcx");
                        asm.AppendLine("    cmovs rcx, rax");
                        asm.AppendLine("    test rdx, rdx");
                        asm.AppendLine("    cmovs rdx, rax");
                        asm.AppendLine("    mov ebx, edx");
                        asm.AppendLine("    shl ebx, 16");
                        asm.AppendLine("    and ecx, 0xFFFF");
                        asm.AppendLine("    or ebx, ecx");
                        asm.AppendLine("    mov ecx, -11");
                        asm.AppendLine("    call GetStdHandle");
                        asm.AppendLine("    mov r12, rax");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    lea rdx, [rsp + 32]");
                        asm.AppendLine("    call GetConsoleScreenBufferInfo");
                        asm.AppendLine("    test eax, eax");
                        asm.AppendLine("    jz _rt_pos_ret");
                        asm.AppendLine("    mov rcx, r12");
                        asm.AppendLine("    mov edx, ebx");
                        asm.AppendLine("    call SetConsoleCursorPosition");
                        asm.AppendLine("_rt_pos_ret:");
                        asm.AppendLine("    add rsp, 64");
                        asm.AppendLine("    pop r13");
                        asm.AppendLine("    pop r12");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_sltln":
                        asm.AppendLine("_rt_sltln:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    sub rsp, 32");
                        asm.AppendLine("    mov rbx, rcx");
                        asm.AppendLine("_rt_sltln_loop:");
                        asm.AppendLine("    cmp rbx, 0");
                        asm.AppendLine("    jle _rt_sltln_done");
                        asm.AppendLine("    mov ecx, 10");
                        asm.AppendLine("    call putchar");
                        asm.AppendLine("    dec rbx");
                        asm.AppendLine("    jmp _rt_sltln_loop");
                        asm.AppendLine("_rt_sltln_done:");
                        asm.AppendLine("    add rsp, 32");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;

                    case "_rt_imprep":
                        asm.AppendLine("_rt_imprep:");
                        asm.AppendLine("    push rbx");
                        asm.AppendLine("    push r12");
                        asm.AppendLine("    push r13");
                        asm.AppendLine("    sub rsp, 32");
                        asm.AppendLine("    lea rax, [_str_vacia]");
                        asm.AppendLine("    test rcx, rcx");
                        asm.AppendLine("    cmovz rcx, rax");
                        asm.AppendLine("    mov rbx, rcx");
                        asm.AppendLine("    mov r12, rdx");
                        asm.AppendLine("    mov ecx, 1");
                        asm.AppendLine("    call __acrt_iob_func");
                        asm.AppendLine("    mov r13, rax");
                        asm.AppendLine("_rt_imprep_loop:");
                        asm.AppendLine("    cmp r12, 0");
                        asm.AppendLine("    jle _rt_imprep_nl");
                        asm.AppendLine("    mov rcx, rbx");
                        asm.AppendLine("    mov rdx, r13");
                        asm.AppendLine("    call fputs");
                        asm.AppendLine("    dec r12");
                        asm.AppendLine("    jmp _rt_imprep_loop");
                        asm.AppendLine("_rt_imprep_nl:");
                        asm.AppendLine("    mov ecx, 10");
                        asm.AppendLine("    call putchar");
                        asm.AppendLine("    add rsp, 32");
                        asm.AppendLine("    pop r13");
                        asm.AppendLine("    pop r12");
                        asm.AppendLine("    pop rbx");
                        asm.AppendLine("    ret");
                        asm.AppendLine();
                        break;
                }
            }
        }
    }
}
