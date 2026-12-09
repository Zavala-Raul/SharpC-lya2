using ScintillaNET;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace Automatas
{
    public partial class Form1 : Form
    {
        // --- Estado del editor y análisis ---
        private List<(int linea, int columna, string token, int estilo)> tokensGlobales
            = new List<(int linea, int columna, string token, int estilo)>();

        private List<(int linea, int columna, string token, int estilo)> tokensTokens2
            = new List<(int linea, int columna, string token, int estilo)>();

        private AnalizadorLexico lexico = new AnalizadorLexico("C:\\DEV\\LyA\\GatoSabeDB.sqlite");

        private List<(int linea, string mensaje)> listaErrores = new List<(int, string)>();
        private int intTotalErrores = 0;

        // --- Variables para el Análisis Sintáctico ---
        private List<(string Tipo, string Valor, int Linea)> tokensSintactico = new List<(string, string, int)>();
        private List<(int Linea, string Mensaje)> erroresSintacticos = new List<(int, string)>();
        private List<(int Linea, string Mensaje)> erroresTipos = new List<(int, string)>();
        private AnalizadorSintacticoLl1 analizadorSintactico =
            new AnalizadorSintacticoLl1(TablaSintacticaSharpC.CrearTablaCompleta());

        // Declaraciones semánticas, distintas del catálogo de lexemas de la salida léxica.
        private List<Simbolo> tablaSimbolos = new List<Simbolo>();
        private List<Funcion> tablaFunciones = new List<Funcion>();
        private Dictionary<string, int> identificadoresLexicos = new Dictionary<string, int>();

        private readonly ComboBox selectorIntermedio = new ComboBox();
        private readonly DataGridView dgvResumenCostos = new DataGridView();
        private readonly DataGridView dgvDetalleCostos = new DataGridView();
        private readonly TextBox txtEnsamblador = new TextBox();
        private readonly TextBox txtSalidaCompilacion = new TextBox();
        private readonly Button btnCompilarEjecutar = new Button();
        private TabPage tabVistaEnsamblador;
        private ResultadoOptimizacion comparacionIntermedio;
        private ResultadoRepresentaciones vistasOriginal, vistasOptimizado;
        private ReporteCostoEjecucion costoOriginal, costoOptimizado;
        private string codigoAsm;

        public Form1()
        {
            InitializeComponent();
            InicializarComparacionIntermedio();
            InicializarCostoEjecucion();
            InicializarCodigoObjeto();
            foreach (DataGridView tabla in new[] { dgvTriplos, dgvNotaciones })
                foreach (DataGridViewColumn columna in tabla.Columns)
                {
                    columna.SortMode = DataGridViewColumnSortMode.NotSortable;
                    columna.MinimumWidth = 100;
                }
            InitializeEditors();
        }


        private void InitializeEditors()
        {
            InitializeSourceEditor();
            InitializeTokensEditor();
        }

        private void InitializeSourceEditor()
        {
            scintilla1.StyleResetDefault();
            scintilla1.Styles[Style.Default].Font = "Consolas";
            scintilla1.Styles[Style.Default].Size = 10;
            scintilla1.Styles[Style.Default].ForeColor = Color.Black;
            scintilla1.Styles[Style.Default].BackColor = Color.LightGray;
            scintilla1.StyleClearAll();

            scintilla1.Margins[0].Width = 40;
            scintilla1.Margins[0].Type = MarginType.Number;
            scintilla1.Margins[0].Sensitive = false;
            scintilla1.Margins[0].Mask = 0;

            scintilla1.Lexer = Lexer.Container;
            scintilla1.StyleNeeded += Scintilla1_StyleNeeded;
            scintilla1.UpdateUI += Scintilla1_UpdateUI;

            scintilla1.Styles[1].ForeColor = Color.Blue;         // PR
            scintilla1.Styles[2].ForeColor = Color.Black;        // ID
            scintilla1.Styles[3].ForeColor = Color.Orange;       // CNU
            scintilla1.Styles[4].ForeColor = Color.Purple;       // Operadores
            scintilla1.Styles[5].ForeColor = Color.Yellow;       // Cadenas
            scintilla1.Styles[6].ForeColor = Color.Coral;        // Caracteres
            scintilla1.Styles[7].ForeColor = Color.GreenYellow;  // Comentarios
            scintilla1.Styles[8].ForeColor = Color.DarkGoldenrod;// Caracteres especiales
            scintilla1.Styles[9].ForeColor = Color.Red;          // Errores
            scintilla1.Styles[10].ForeColor = Color.Black;       // ASIG

            scintilla1.TabWidth = 5;
            scintilla1.UseTabs = false;

            var indError = scintilla1.Indicators[0];
            indError.Style = IndicatorStyle.StraightBox;
            indError.ForeColor = Color.Red;
            indError.Alpha = 40;
            indError.OutlineAlpha = 255;
        }

        private void InitializeTokensEditor()
        {
            scintilla2.StyleResetDefault();
            scintilla2.Styles[Style.Default].Font = "Consolas";
            scintilla2.Styles[Style.Default].Size = 10;
            scintilla2.Styles[Style.Default].ForeColor = Color.Black;
            scintilla2.Styles[Style.Default].BackColor = Color.LightGray;
            scintilla2.StyleClearAll();

            scintilla2.Margins[0].Width = 40;
            scintilla2.Margins[0].Type = MarginType.Number;
            scintilla2.Margins[0].Sensitive = false;
            scintilla2.Margins[0].Mask = 0;

            scintilla2.Lexer = Lexer.Container;
            scintilla2.StyleNeeded += Scintilla2_StyleNeeded;

            scintilla2.Styles[1].ForeColor = Color.Blue;
            scintilla2.Styles[2].ForeColor = Color.Black;
            scintilla2.Styles[3].ForeColor = Color.Orange;
            scintilla2.Styles[4].ForeColor = Color.Purple;
            scintilla2.Styles[5].ForeColor = Color.Yellow;
            scintilla2.Styles[6].ForeColor = Color.Coral;
            scintilla2.Styles[7].ForeColor = Color.GreenYellow;
            scintilla2.Styles[8].ForeColor = Color.DarkGoldenrod;
            scintilla2.Styles[9].ForeColor = Color.Red;
            scintilla2.Styles[10].ForeColor = Color.Black;
        }


        private void EjecutarAnalisisSintactico()
        {
            erroresSintacticos.AddRange(
                analizadorSintactico.Analizar(tokensSintactico, scintilla1.Lines.Count));
        }

        private void EjecutarVerificacionTipos()
        {
            var verificador = new VerificadorTipos(null);
            verificador.Verificar(tokensSintactico);
            tablaSimbolos.AddRange(verificador.TablaAmbitos.Simbolos.Where(s => s.Clase != "FUNCION"));
            tablaFunciones.AddRange(verificador.TablaAmbitos.Funciones);
            erroresTipos.AddRange(verificador.Errores);
            if (erroresTipos.Count == 0)
                MostrarCodigoIntermedio(new GeneradorCodigoIntermedio().Generar(verificador),
                    verificador.TablaAmbitos);
        }

        private void LimpiarCodigoIntermedio()
        {
            comparacionIntermedio = null;
            vistasOriginal = vistasOptimizado = null;
            costoOriginal = costoOptimizado = null;
            codigoAsm = null;
            btnCompilarEjecutar.Enabled = false;
            txtSalidaCompilacion.Clear();
            selectorIntermedio.SelectedIndex = 0;
            selectorIntermedio.Enabled = false;
            LimpiarVistasIntermedio();
            dgvResumenCostos.Rows.Clear();
            dgvDetalleCostos.Rows.Clear();
            dgvErroresGeneracion.Rows.Clear();
            dgvErroresGeneracion.Visible = false;
        }

        private void LimpiarVistasIntermedio()
        {
            dgvCuadruplos.Rows.Clear();
            txtCodigoIntermedio.Clear();
            dgvTriplos.Rows.Clear();
            txtCodigoP.Clear();
            dgvNotaciones.Rows.Clear();
            txtEnsamblador.Clear();
        }

        private void MostrarCodigoIntermedio(ResultadoCodigoIntermedio resultado, TablaAmbitos tabla)
        {
            LimpiarCodigoIntermedio();
            var original = ConstructorRepresentaciones.Construir(resultado);
            if (MostrarErroresGeneracion(original)) return;
            var comparacion = new OptimizadorCodigoIntermedio().Optimizar(resultado);
            var optimizado = ConstructorRepresentaciones.Construir(comparacion.Optimizado);
            if (MostrarErroresGeneracion(optimizado)) return;

            var generadorAsm = new GeneradorEnsambladorX64();
            var resAsm = generadorAsm.Generar(comparacion.Optimizado.Instrucciones, tabla);

            comparacionIntermedio = comparacion;
            vistasOriginal = original;
            vistasOptimizado = optimizado;
            codigoAsm = resAsm.Exitoso
                ? resAsm.CodigoAsm
                : "; " + string.Join("\r\n; ", resAsm.Errores.Select(e => e.Mensaje));
            btnCompilarEjecutar.Enabled = resAsm.Exitoso;
            selectorIntermedio.Enabled = true;
            MostrarCostoEjecucion(tabla);
            MostrarVersionIntermedio();
        }

        private bool MostrarErroresGeneracion(ResultadoRepresentaciones vistas)
        {
            if (vistas.Errores.Count == 0) return false;
            foreach (var error in vistas.Errores)
                dgvErroresGeneracion.Rows.Add(error.Linea, error.Mensaje);
            dgvErroresGeneracion.Visible = true;
            return true;
        }

        private void InicializarComparacionIntermedio()
        {
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
            selectorIntermedio.Name = "selectorIntermedio";
            selectorIntermedio.Font = new Font("Microsoft Sans Serif", 9.5F);
            selectorIntermedio.DropDownStyle = ComboBoxStyle.DropDownList;
            selectorIntermedio.Items.AddRange(new object[] { "Original", "Optimizado" });
            selectorIntermedio.SelectedIndex = 0;
            selectorIntermedio.Enabled = false;
            selectorIntermedio.Dock = DockStyle.Top;
            selectorIntermedio.SelectedIndexChanged += (sender, e) => MostrarVersionIntermedio();
            panel.Controls.Add(selectorIntermedio);
            panelCodigoIntermedio.Controls.Add(panel);
            panel.BringToFront();
        }

        private void InicializarCostoEjecucion()
        {
            ConfigurarGrid(dgvResumenCostos, "Concepto", "Original", "Optimizado", "Resultado");
            ConfigurarGrid(dgvDetalleCostos, "Concepto", "Región", "Bytes", "% memoria",
                "Accesos", "Frecuencia", "Qué se toma en cuenta", "Costo", "% costo");
            foreach (string oculta in new[] { "Región", "Bytes", "% memoria", "Accesos", "Frecuencia" })
                dgvDetalleCostos.Columns[oculta].Visible = false;
            dgvDetalleCostos.Columns["Concepto"].FillWeight = 26;
            dgvDetalleCostos.Columns["Qué se toma en cuenta"].FillWeight = 46;
            dgvDetalleCostos.Columns["Costo"].FillWeight = 14;
            dgvDetalleCostos.Columns["% costo"].FillWeight = 14;

            var resumen = new Panel { Dock = DockStyle.Top, Height = 156, Padding = new Padding(4) };
            var detalle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
            resumen.Controls.Add(dgvResumenCostos);
            detalle.Controls.Add(dgvDetalleCostos);
            var pagina = new TabPage("Costo de ejecución") { UseVisualStyleBackColor = true };
            pagina.Controls.Add(detalle);
            pagina.Controls.Add(resumen);
            tabVistasIntermedio.TabPages.Add(pagina);
        }

        private void InicializarCodigoObjeto()
        {
            txtEnsamblador.Multiline = true;
            txtEnsamblador.ReadOnly = true;
            txtEnsamblador.ScrollBars = ScrollBars.Both;
            txtEnsamblador.WordWrap = false;
            txtEnsamblador.BackColor = Color.White;
            txtEnsamblador.Font = new Font("Consolas", 10F);
            txtEnsamblador.Dock = DockStyle.Fill;

            txtSalidaCompilacion.Multiline = true;
            txtSalidaCompilacion.ReadOnly = true;
            txtSalidaCompilacion.ScrollBars = ScrollBars.Vertical;
            txtSalidaCompilacion.BackColor = Color.FromArgb(245, 247, 250);
            txtSalidaCompilacion.Font = new Font("Consolas", 9F);
            txtSalidaCompilacion.Dock = DockStyle.Bottom;
            txtSalidaCompilacion.Height = 96;

            tabVistaEnsamblador = new TabPage("Ensamblador (x86-64)") { UseVisualStyleBackColor = true };
            tabVistaEnsamblador.Controls.Add(txtEnsamblador);
            tabVistaEnsamblador.Controls.Add(txtSalidaCompilacion);
            tabVistasIntermedio.TabPages.Add(tabVistaEnsamblador);

            btnCompilarEjecutar.Name = "btnCompilarEjecutar";
            btnCompilarEjecutar.Text = "Compilar y ejecutar (.exe)";
            btnCompilarEjecutar.Dock = DockStyle.Right;
            btnCompilarEjecutar.Width = 175;
            btnCompilarEjecutar.UseVisualStyleBackColor = true;
            btnCompilarEjecutar.Enabled = false;
            btnCompilarEjecutar.Click += btnCompilarEjecutar_Click;

            panelCodigoIntermedio.Controls.Add(btnCompilarEjecutar);
            panelCodigoIntermedio.Controls.SetChildIndex(
                panelCodigoIntermedio.Controls.Cast<Control>().First(c => c.Dock == DockStyle.Fill), 0);
        }

        private void btnCompilarEjecutar_Click(object sender, EventArgs e)
        {
            if (comparacionIntermedio == null || string.IsNullOrEmpty(codigoAsm)) return;
            var resultado = CompiladorNativoX64.Compilar(codigoAsm);
            if (!resultado.Exitoso)
            {
                txtSalidaCompilacion.Text = resultado.MensajeError;
                if (tabVistaEnsamblador != null) tabVistasIntermedio.SelectedTab = tabVistaEnsamblador;
                MessageBox.Show(resultado.MensajeError, "Error de compilación nativa",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            txtSalidaCompilacion.Text =
                "Compilación x86-64 completada:\r\n" +
                "  ASM: " + resultado.RutaAsm + "\r\n" +
                "  OBJ: " + resultado.RutaObj + "\r\n" +
                "  EXE: " + resultado.RutaExe;
            CompiladorNativoX64.EjecutarEnConsola(resultado.RutaExe);
        }

        private static void ConfigurarGrid(DataGridView grid, params string[] columnas)
        {
            grid.Name = grid.GetHashCode().ToString(CultureInfo.InvariantCulture);
            grid.Dock = DockStyle.Fill;
            grid.BackgroundColor = Color.White;
            grid.Font = new Font("Consolas", 9.5F);
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.ColumnHeadersHeight = 28;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            foreach (string columna in columnas)
            {
                grid.Columns.Add(columna, columna);
                grid.Columns[grid.Columns.Count - 1].SortMode = DataGridViewColumnSortMode.NotSortable;
            }
        }

        private void MostrarCostoEjecucion(TablaAmbitos tabla)
        {
            costoOriginal = CalculadorCostoEjecucion.Calcular(comparacionIntermedio.Original, vistasOriginal, tabla);
            costoOptimizado = CalculadorCostoEjecucion.Calcular(comparacionIntermedio.Optimizado, vistasOptimizado, tabla);
            dgvResumenCostos.Rows.Clear();
            double ahorro = costoOriginal.CostoTotal == 0
                ? 0 : 100 * (costoOriginal.CostoTotal - costoOptimizado.CostoTotal) / costoOriginal.CostoTotal;
            int filaTotal = dgvResumenCostos.Rows.Add("Costo total (unidades)", Numero(costoOriginal.CostoTotal),
                Numero(costoOptimizado.CostoTotal), Porcentaje(ahorro) + " de ahorro");
            dgvResumenCostos.Rows[filaTotal].DefaultCellStyle.Font = new Font("Consolas", 9.5F, FontStyle.Bold);
            dgvResumenCostos.Rows.Add("Accesos a variables", costoOriginal.AccesosMemoria.ToString(),
                costoOptimizado.AccesosMemoria.ToString(), "load/store");
            dgvResumenCostos.Rows.Add("Ciclos detectados", costoOriginal.Ciclos.Count.ToString(),
                costoOptimizado.Ciclos.Count.ToString(), "iteraciones en el detalle");
            dgvResumenCostos.Rows.Add("Bytes declarados", costoOriginal.BytesVariables.ToString(),
                costoOptimizado.BytesVariables.ToString(), "variables del programa");
  
        }

        private void MostrarDetalleCostos()
        {
            if (costoOriginal == null || costoOptimizado == null) return;
            var costo = selectorIntermedio.SelectedIndex == 1 ? costoOptimizado : costoOriginal;
            dgvDetalleCostos.Rows.Clear();
            int accesosVars = costo.Variables.Sum(v => v.Accesos);
            long ejecVars = costo.Variables.Sum(v => v.Ejecuciones);
            double costoVars = costo.Variables.Sum(v => v.Costo);
            double pctVars = costo.Variables.Sum(v => v.PorcentajeCosto);
            if (accesosVars > 0)
            {
                string ejec = ejecVars == accesosVars
                    ? "" : " · " + ejecVars.ToString(CultureInfo.InvariantCulture) + " ejec.";
                string detalleVars = accesosVars + " load/store de variables (1 + bytes)" + ejec;
                dgvDetalleCostos.Rows.Add("Variables", "—", costo.BytesVariables.ToString(),
                    Porcentaje(costo.BytesVariables == 0 ? 0 : 100), accesosVars.ToString(),
                    ejecVars.ToString(CultureInfo.InvariantCulture), detalleVars,
                    Numero(costoVars), Porcentaje(pctVars));
            }
            foreach (var rubro in costo.Desglose)
            {
                dgvDetalleCostos.Rows.Add(rubro.Nombre, "—", "—", "—",
                    rubro.Instrucciones.ToString(), rubro.Ejecuciones.ToString(CultureInfo.InvariantCulture),
                    DescripcionRubro(rubro), Numero(rubro.Costo), Porcentaje(rubro.PorcentajeCosto));
            }
            foreach (var ciclo in costo.Ciclos)
            {
                string iteraciones = ciclo.Iteraciones.HasValue
                    ? ciclo.Iteraciones.Value.ToString(CultureInfo.InvariantCulture) : "N/D";
                string detalle = ciclo.Certero
                    ? iteraciones + " vueltas (" + ciclo.Observacion + ")"
                    : "Vueltas N/D (" + ciclo.Observacion + ")";
                dgvDetalleCostos.Rows.Add("Ciclo " + ciclo.Etiqueta + " (" + ciclo.Tipo + ")",
                    "—", "—", "—", "—", iteraciones, detalle, "—", ciclo.Certero ? "Incluido" : "N/D");
            }
            int filaFinal = dgvDetalleCostos.Rows.Add("Total", "—", costo.BytesVariables.ToString(),
                Porcentaje(costo.BytesVariables == 0 ? 0 : 100), costo.AccesosMemoria.ToString(), "—",
                Estado(costo), Numero(costo.CostoTotal), Porcentaje(costo.CostoTotal == 0 ? 0 : 100));
            dgvDetalleCostos.Rows[filaFinal].DefaultCellStyle.Font = new Font("Consolas", 9.5F, FontStyle.Bold);
        }

        private static string DescripcionRubro(RubroCosto rubro)
        {
            string ejec = rubro.Ejecuciones == rubro.Instrucciones
                ? "" : " · " + rubro.Ejecuciones.ToString(CultureInfo.InvariantCulture) + " ejec.";
            string ops = string.Join(", ", rubro.Operaciones);
            switch (rubro.Nombre)
            {
                case "Temporales":
                    return rubro.Instrucciones + " load/store de temporales (1 + bytes)" + ejec;
                case "Constantes":
                    return rubro.Instrucciones + " load de literales (1 + bytes)" + ejec;
                case "Operaciones":
                    return rubro.Instrucciones + " instrucciones (" + ops + ")" + ejec;
                case "Saltos":
                    return rubro.Instrucciones + " saltos (" + ops + ")" + ejec;
                case "Llamadas y pila":
                    return rubro.Instrucciones + " instrucciones de pila (" + ops + ")" + ejec;
                default:
                    return rubro.Instrucciones + " servicio(s) (" + ops + ")" + ejec;
            }
        }

        private static string Numero(double valor) => valor.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Porcentaje(double valor) => Numero(valor) + "%";

        private static string Estado(ReporteCostoEjecucion costo) =>
            costo.HayDatosInciertos ? "Con datos inciertos" : "Estimación cerrada";

        private void MostrarVersionIntermedio()
        {
            if (comparacionIntermedio == null) return;
            bool optimizado = selectorIntermedio.SelectedIndex == 1;
            var resultado = optimizado ? comparacionIntermedio.Optimizado : comparacionIntermedio.Original;
            var vistas = optimizado ? vistasOptimizado : vistasOriginal;
            LimpiarVistasIntermedio();
            var formato = new FormateadorCodigoIntermedio(comparacionIntermedio.Original.Instrucciones);
            // Todas las conversiones se preparan antes de llenar cualquier control.
            string codigo = formato.ComoTexto(resultado.Instrucciones);
            string codigoP = ConstructorRepresentaciones.TextoP(vistas.CodigoP, formato);
            txtCodigoIntermedio.Text = codigo;
            txtCodigoP.Text = codigoP;
            txtEnsamblador.Text = codigoAsm ?? "";
            foreach (var q in resultado.Instrucciones)
            {
                int fila = dgvCuadruplos.Rows.Add(formato.Operando(q.Destino), formato.Operando(q.Fuente1),
                    formato.Operando(q.Fuente2), q.Operacion);
                foreach (DataGridViewCell celda in dgvCuadruplos.Rows[fila].Cells)
                    celda.ToolTipText = "Línea " + q.Linea + "; tipo de resultado: " + q.TipoResultado +
                        "; tipo de destino: " + (q.Destino?.Tipo ?? "—") +
                        "; función: " + (q.FuncionContenedora == null ? "INI" :
                            q.FuncionContenedora.Nombre + "#" + q.FuncionContenedora.Numero);
            }
            foreach (var t in vistas.Triplos)
            {
                int fila = dgvTriplos.Rows.Add(formato.Operando(t.Objeto), formato.Operando(t.Fuente),
                    string.IsNullOrEmpty(t.Operador) ? "—" : t.Operador);
                foreach (DataGridViewCell celda in dgvTriplos.Rows[fila].Cells)
                    celda.ToolTipText = "Línea " + t.Origen.Linea + "; tipo tras esta instrucción: " + t.TipoResultado;
            }
            foreach (var n in vistas.Notaciones)
            {
                string contexto = n.Origen.Linea + " / " + n.Origen.Contexto +
                    (n.Origen.FuncionContenedora == null ? "" : " / " + n.Origen.FuncionContenedora.Nombre);
                dgvNotaciones.Rows.Add(contexto, n.Infija, n.Prefija, n.Postfija);
            }
            MostrarDetalleCostos();
        }

        private void btnGenerarCuadruplos_Click(object sender, EventArgs e)
        {
            btnEjecutar_Click(sender, e);
            tabResultados.SelectedTab = tabCodigoIntermedio;
        }

        private void ReAnalizarTodo()
        {
            tokensGlobales.Clear();
            for (int i = 0; i < scintilla1.Lines.Count; i++) ReAnalizarLinea(i);
        }

        private void ReAnalizarLinea(int linea)
        {
            string texto = scintilla1.Lines[linea].Text;
            tokensGlobales.RemoveAll(t => t.linea == linea);

            var tokens = TokenizarLinea(texto, linea);
            foreach (var tk in tokens)
            {
                string token = tk.token.Trim();
                if (token.StartsWith("//"))
                {
                    tokensGlobales.Add((linea, tk.columna, token, 7));
                    PintarToken(linea, tk.columna, token.Length, 7);
                    continue;
                }

                string resultado = lexico.AnalizarCadena(token);
                int estilo = ObtenerEstilo(resultado);

                tokensGlobales.Add((linea, tk.columna, token, estilo));
                PintarToken(linea, tk.columna, token.Length, estilo);
            }
        }

        private void ResaltarLineasError()
        {
            scintilla1.IndicatorCurrent = 0;
            scintilla1.IndicatorClearRange(0, scintilla1.TextLength);

            foreach (var err in listaErrores)
            {
                int lineaIndex = err.linea - 1;
                if (lineaIndex < 0 || lineaIndex >= scintilla1.Lines.Count) continue;

                var linea = scintilla1.Lines[lineaIndex];
                scintilla1.IndicatorCurrent = 0;
                scintilla1.IndicatorFillRange(linea.Position, linea.Length);
            }
        }

        private void Scintilla1_UpdateUI(object sender, UpdateUIEventArgs e)
        {
            int linea = scintilla1.CurrentLine;
            ReAnalizarLinea(linea);
        }

        private void scintilla1_TextChanged(object sender, EventArgs e)
        {
            LimpiarCodigoIntermedio();
            scintilla1.StartStyling(0);
            scintilla1.SetStyling(scintilla1.TextLength, 0);

            ReAnalizarTodo();
            scintilla1.Refresh();
        }

        private void Scintilla1_StyleNeeded(object sender, StyleNeededEventArgs e)
        {
            foreach (var tk in tokensGlobales) PintarToken(tk.linea, tk.columna, tk.token.Length, tk.estilo);
        }

        private void Scintilla2_StyleNeeded(object sender, StyleNeededEventArgs e)
        {
            foreach (var tk in tokensTokens2) PintarTokenEnScintilla2(tk.linea, tk.columna, tk.token.Length, tk.estilo);
        }

        private void PintarToken(int linea, int columnaInicio, int longitud, int estilo)
        {
            try { int pos = scintilla1.Lines[linea].Position + columnaInicio; scintilla1.StartStyling(pos); scintilla1.SetStyling(longitud, estilo); } catch { }
        }

        private void PintarTokenEnScintilla2(int linea, int columnaInicio, int longitud, int estilo)
        {
            try { if (linea < 0 || linea >= scintilla2.Lines.Count) return; int pos = scintilla2.Lines[linea].Position + columnaInicio; scintilla2.StartStyling(pos); scintilla2.SetStyling(longitud, estilo); } catch { }
        }

        private List<(int linea, int columna, string token)> TokenizarLinea(string linea, int numLinea)
        {
            return TokenizadorFuenteSharpC.TokenizarLinea(linea, numLinea);
        }
        private bool IsTokenInvalido(string tokenResultado)
        {
            if (string.IsNullOrEmpty(tokenResultado)) return false;
            string lower = tokenResultado.ToLower();
            return lower.Contains("inválido") || lower.Contains("inválida") || lower.Contains("error");
        }

        private int ObtenerEstilo(string resultado)
        {
            if (IsTokenInvalido(resultado)) return 9;
            resultado = resultado.Replace("TOKEN: ", "");

            if (resultado.StartsWith("PR")) return 1;
            if (resultado.StartsWith("ID")) return 2;
            if (resultado.StartsWith("CN")) return 3;
            if (resultado.StartsWith("OP")) return 4;
            if (resultado.StartsWith("CAD")) return 5;
            if (resultado.StartsWith("CAR")) return 6;
            if (resultado.StartsWith("COM")) return 7;
            if (resultado.StartsWith("CE")) return 8;
            if (resultado.StartsWith("ASIG")) return 10;
            return 9;
        }

        private int RegistrarIdentificadorLexico(string nombre)
        {
            if (!identificadoresLexicos.TryGetValue(nombre, out int numero))
            {
                numero = identificadoresLexicos.Count + 1;
                identificadoresLexicos.Add(nombre, numero);
            }
            return numero;
        }

        private void LlenarDgvErrores()
        {
            dgvErrores.Rows.Clear();
            foreach (var err in listaErrores) dgvErrores.Rows.Add(err.linea, err.mensaje);
        }

        private void LlenarDgvErroresSintaxis()
        {
            if (dgvErroresSintaxis != null)
            {
                dgvErroresSintaxis.Rows.Clear();
                foreach (var err in erroresSintacticos) dgvErroresSintaxis.Rows.Add(err.Linea, err.Mensaje);
                foreach (var err in erroresTipos) dgvErroresSintaxis.Rows.Add(err.Linea, err.Mensaje);
            }
        }

        private void LlenarTablaSimbolos()
        {
            dgvSimbolos.Rows.Clear();
            foreach (var sim in tablaSimbolos.OrderBy(s => s.Numero))
            {
                dgvSimbolos.Rows.Add(sim.Numero, sim.Nombre, sim.Tipo, sim.Valor,
                    sim.Ambito?.Nombre ?? "—", sim.Clase, sim.LineaDeclaracion,
                    sim.Region?.Nombre ?? "—",
                    sim.TamanoBytes.HasValue ? sim.TamanoBytes.Value.ToString() : "—",
                    sim.DesplazamientoBytes.HasValue ? sim.DesplazamientoBytes.Value.ToString() : "—");
            }
        }

        private void LlenarTablaFunciones()
        {
            dgvFunciones.Rows.Clear();
            foreach (var f in tablaFunciones)
            {
                string listaParams = string.Join(", ", f.Parametros.Select(p => $"{p.tipo} {p.nombre}"));
                string cuerpo = (f.LineaCuerpoInicio > 0 && f.LineaCuerpoFin > 0) ? $"{f.LineaCuerpoInicio} - {f.LineaCuerpoFin}" : "—";
                dgvFunciones.Rows.Add(f.Nombre, f.TipoRetorno, listaParams, cuerpo,
                    f.Region?.Nombre ?? "—", f.Region != null ? f.TamanoMarcoBytes.ToString() : "—");
            }
        }

    //    private string ObtenerValorAsignadoEnLinea(
    //string lineaTexto,
    //List<(int linea, int columna, string token)> tokensLinea)
    //    {
    //        int idxAsig = -1;

    //        foreach (var tk in tokensLinea)
    //        {
    //            string resultado = lexico.AnalizarCadena(tk.token)
    //                                     .Replace("TOKEN: ", "")
    //                                     .Trim();

    //            if (resultado == "ASIG")
    //            {
    //                idxAsig = tk.columna;
    //                break;
    //            }
    //        }

    //        if (idxAsig == -1)
    //            return "";

    //        int idxPuntoComa = lineaTexto.IndexOf(';', idxAsig);

    //        if (idxPuntoComa == -1)
    //            idxPuntoComa = lineaTexto.Length;

    //        string valor = lineaTexto.Substring(
    //            idxAsig + 1,
    //            idxPuntoComa - idxAsig - 1);

    //        return valor.Trim();
    //    }

        private void GuardarArchivo()
        {
            if (HayTextoConError())
            {
                var result = MessageBox.Show("¿Estás seguro de guardar el código fuente si hay errores presentes?", "Advertencia", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (result == DialogResult.No) return;
            }
            using (SaveFileDialog save = new SaveFileDialog())
            {
                save.Filter = "Archivos de texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*";
                save.Title = "Guardar archivo";
                if (save.ShowDialog() == DialogResult.OK)
                {
                    System.IO.File.WriteAllText(save.FileName, scintilla1.Text);
                    MessageBox.Show("Archivo guardado correctamente.");
                }
            }
        }

        private void CargarArchivo()
        {
            using (OpenFileDialog open = new OpenFileDialog())
            {
                open.Filter = "Archivos de texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*";
                open.Title = "Abrir archivo";
                if (open.ShowDialog() == DialogResult.OK)
                {
                    string contenido = System.IO.File.ReadAllText(open.FileName);
                    scintilla1.Text = contenido;
                    tokensGlobales.Clear();
                    ReAnalizarTodo();
                }
            }
        }

        private void btnEjecutar_Click(object sender, EventArgs e)
        {
            LimpiarCodigoIntermedio();
            tokensGlobales.Clear();
            tokensTokens2.Clear();
            listaErrores.Clear();
            tablaSimbolos.Clear();
            tablaFunciones.Clear();
            dgvErroresSintaxis.Rows.Clear();
            identificadoresLexicos.Clear();
            scintilla2.Text = "";
            intTotalErrores = 0;

            tokensSintactico.Clear();
            erroresSintacticos.Clear();
            erroresTipos.Clear();

            int totalLineas = scintilla1.Lines.Count;

            for (int i = 0; i < totalLineas; i++)
            {
                string linea = scintilla1.Lines[i].Text;
                var tokens = TokenizarLinea(linea, i + 1);

                for (int tIdx = 0; tIdx < tokens.Count; tIdx++)
                {
                    var tk = tokens[tIdx];
                    int lineaToken = tk.linea;
                    int columna = tk.columna;
                    string lexema = tk.token.Trim();

                    if (lexema.StartsWith("//"))
                    {
                        AgregarTokenATabla("COM", 7);
                        continue;
                    }

                    try
                    {
                        string resultado = lexico.AnalizarCadena(lexema);
                        string resultadoNormalizado = resultado.Replace("TOKEN: ", "");
                        int estiloToken = ObtenerEstilo(resultado);

                        if (IsTokenInvalido(resultado))
                        {
                            listaErrores.Add((lineaToken, resultado));
                            AgregarTokenATabla(resultado, 9);
                            continue;
                        }

                        string tokenSintactico = resultadoNormalizado;

                        if (tokenSintactico.Contains(" "))
                            tokenSintactico = tokenSintactico.Split(' ')[0];

                        if (tokenSintactico == "CN")
                            tokenSintactico = "CNU";

                        if (tokenSintactico.StartsWith("IDV"))
                            tokenSintactico = "IDV";
                        if (tokenSintactico.StartsWith("IDF"))
                            tokenSintactico = "IDF";

                        if (!tokenSintactico.StartsWith("COM"))
                        {
                            tokensSintactico.Add((tokenSintactico, lexema, lineaToken));
                        }

                        if (resultadoNormalizado.StartsWith("IDV"))
                        {
                            int num = RegistrarIdentificadorLexico(lexema);
                            AgregarTokenATabla(resultadoNormalizado + num.ToString(), estiloToken);
                            continue;
                        }

                        AgregarTokenATabla(resultadoNormalizado, estiloToken);
                    }
                    catch
                    {
                        listaErrores.Add((lineaToken, "ERROR_INTERNO"));
                        AgregarTokenATabla("ERROR_INTERNO", 9);
                    }
                }

                NuevaLineaTokens();
            }

            if (listaErrores.Count == 0 && tokensSintactico.Count > 0)
            {
                EjecutarAnalisisSintactico();

                if (erroresSintacticos.Count == 0)
                {
                    EjecutarVerificacionTipos();
                }
            }

            intTotalErrores = listaErrores.Count;
            lblTotalErrores.Text = "Total de Errores Léxicos: " + intTotalErrores.ToString();
            LlenarDgvErrores();
            LlenarDgvErroresSintaxis();
            LlenarTablaSimbolos();
            LlenarTablaFunciones();
            ResaltarLineasError();

            scintilla2.Refresh();
        }

        private void GuardarTokens()
        {
            if (string.IsNullOrWhiteSpace(scintilla2.Text))
            {
                MessageBox.Show("No es posible guardar Tokens porque no existen.", "Operación Cancelada", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (listaErrores.Count > 0)
            {
                MessageBox.Show("No es posible guardar Tokens. Existen Errores de Tokens.", "Operación Cancelada", MessageBoxButtons.OK, MessageBoxIcon.Stop);
                return;
            }
            using (SaveFileDialog save = new SaveFileDialog())
            {
                save.Filter = "Archivos de texto (*.txt)|*.txt|Todos los archivos (*.*)|*.*";
                save.Title = "Guardar archivo de tokens";
                if (save.ShowDialog() == DialogResult.OK)
                {
                    System.IO.File.WriteAllText(save.FileName, scintilla2.Text);
                    MessageBox.Show("Tokens guardados correctamente.");
                }
            }
        }

        private void btnGuardarPrograma_Click(object sender, EventArgs e) => GuardarArchivo();
        private void btnCargarPrograma_Click(object sender, EventArgs e) => CargarArchivo();
        private void btnGuardarArchivoTokens_Click(object sender, EventArgs e) => GuardarTokens();

        private void NuevaLineaTokens() { scintilla2.AppendText("\n"); }

        private void AgregarTokenATabla(string token, int estilo = -1)
        {
            string t = token.Replace("TOKEN: ", "");

            if (scintilla2.Lines.Count == 1 && scintilla2.Lines[0].Text == "")
            {
                scintilla2.AppendText(t);
                if (estilo >= 0) tokensTokens2.Add((0, 0, t, estilo));
                return;
            }

            int ultima = scintilla2.Lines.Count - 1;
            string textoUltima = scintilla2.Lines[ultima].Text;
            int columnaInicio = (textoUltima.Length == 0) ? 0 : textoUltima.Length + 1;

            if (textoUltima.Trim().Length == 0) scintilla2.AppendText(t);
            else scintilla2.AppendText(" " + t);

            if (estilo >= 0) tokensTokens2.Add((ultima, columnaInicio, t, estilo));
        }

        private void linkLabel1_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) { }
        private void dgvFunciones_CellContentClick(object sender, DataGridViewCellEventArgs e) { }
        private void scintilla2_CharAdded(object sender, CharAddedEventArgs e) { }

        private void scintilla1_CharAdded(object sender, CharAddedEventArgs e)
        {
            int pos = scintilla1.CurrentPosition;
            if (pos >= 5)
            {
                int maxCheck = Math.Min(pos, 20);
                string texto = scintilla1.GetTextRange(pos - maxCheck, maxCheck);
                int count = 0;
                for (int i = texto.Length - 1; i >= 0; i--) { if (texto[i] == ' ') count++; else break; }
                if (count > 0 && count % 5 == 0)
                {
                    int tabs = count / 5;
                    scintilla1.DeleteRange(pos - count, count);
                    for (int i = 0; i < tabs; i++) scintilla1.InsertText(pos - count + i, "\t");
                    scintilla1.GotoPosition(pos - count + tabs);
                }
            }
        }

        private bool HayTextoConError()
        {
            for (int i = 0; i < scintilla1.TextLength; i++)
            {
                int style = scintilla1.GetStyleAt(i);
                if (style == 9) return true;
            }
            return false;
        }

        private void Form1_Load(object sender, EventArgs e)
        {

        }

        private void panelCodigoIntermedio_Paint(object sender, PaintEventArgs e)
        {

        }

        private void label7_Click(object sender, EventArgs e)
        {

        }
    }
}


