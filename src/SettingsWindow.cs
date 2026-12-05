using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace CrystalUI
{
    internal class SettingsWindow : Window
    {
        readonly Config cfg;
        string page = "general";
        ScrollViewer scroller;
        Grid root;
        bool glass;

        public SettingsWindow(Config config)
        {
            cfg = config;
            Title = "CrystalUI — Configurações";
            Width = 1000;
            Height = 700;
            MinWidth = 820;
            MinHeight = 540;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = Theme.Font;
            FontSize = Tokens.TypeBody;
            Foreground = Theme.Text;
            UseLayoutRounding = true;
            Background = Theme.Solid(Tokens.BgBase);
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 44,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(-1),
                UseAeroCaptionButtons = true, // native Windows 11 buttons (dark), drawn by DWM
                CornerRadius = new CornerRadius(0),
            });
            SourceInitialized += (s, e) => ApplyBackdrop();
            StateChanged += (s, e) =>
            {
                // a maximised custom-chrome window overhangs the screen by its resize border
                if (root != null) root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
            };
            Build();
        }

        void ApplyBackdrop()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            int corner = 2; // round
            Native.DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
            uint border = (uint)(Tokens.BorderDefault.R | (Tokens.BorderDefault.G << 8) | (Tokens.BorderDefault.B << 16));
            Native.DwmSetWindowAttributeUInt(hwnd, 34, ref border, 4);
            glass = false;
            if (Theme.TransparencyEnabled)
            {
                int type = 3; // DWMSBT_TRANSIENTWINDOW (acrylic)
                glass = Native.DwmSetWindowAttribute(hwnd, 38, ref type, 4) == 0;
            }
            if (glass) HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
            Background = glass ? Theme.Solid(Theme.WithA(Tokens.BgBase, Tokens.OpacityWindow)) : Theme.Solid(Tokens.BgBase);
        }

        // Frame
        public void Build()
        {
            double offset = scroller != null ? scroller.VerticalOffset : 0;

            root = new Grid { Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // navigation
            var navRoot = new DockPanel { Background = Theme.Solid(Theme.WithA(Tokens.BgBase, 0.35)) };
            var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 18, 0, 26) };
            brand.Children.Add(Brand.Symbol(28, Theme.AccentColor));
            var word = Theme.Wordmark(19);
            word.Margin = new Thickness(10, 0, 0, 1);
            brand.Children.Add(word);
            DockPanel.SetDock(brand, Dock.Top);
            navRoot.Children.Add(brand);

            var version = Theme.Label("Versão " + AppVersion, Tokens.TypeCaption - 1, Theme.Faint);
            version.Margin = new Thickness(26, 0, 0, 18);
            DockPanel.SetDock(version, Dock.Bottom);
            navRoot.Children.Add(version);

            var nav = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
            NavItem(nav, "general", "", "Geral");
            NavItem(nav, "look", "", "Aparência");
            NavItem(nav, "behavior", "", "Comportamento");
            NavItem(nav, "shortcuts", "", "Atalhos");
            NavItem(nav, "integrations", "", "Integrações");
            NavItem(nav, "advanced", "", "Avançado");
            NavItem(nav, "about", "", "Sobre");
            navRoot.Children.Add(nav);
            root.Children.Add(navRoot);

            var divider = new Border { Background = Theme.Separator };
            Grid.SetColumn(divider, 1);
            root.Children.Add(divider);

            // content: caption buttons + page
            var content = new DockPanel();
            var caption = new Border { Height = 40 }; // room for the native caption buttons
            DockPanel.SetDock(caption, Dock.Top);
            content.Children.Add(caption);

            var body = new StackPanel { Margin = new Thickness(40, 0, 40, 40), MaxWidth = 780, HorizontalAlignment = HorizontalAlignment.Stretch };
            switch (page)
            {
                case "look": PageLook(body); break;
                case "behavior": PageBehavior(body); break;
                case "shortcuts": PageShortcuts(body); break;
                case "integrations": PageIntegrations(body); break;
                case "advanced": PageAdvanced(body); break;
                case "about": PageAbout(body); break;
                default: PageGeneral(body); break;
            }
            scroller = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly, Focusable = false };
            content.Children.Add(scroller);
            Grid.SetColumn(content, 2);
            root.Children.Add(content);

            Content = root;
            scroller.ScrollToVerticalOffset(offset);
        }

        // Deep links: CrystalUI.exe --settings <page>  (ids or Portuguese names)
        static readonly string[] Pages = { "general", "look", "behavior", "shortcuts", "integrations", "advanced", "about" };
        static readonly string[] PageNames = { "geral", "aparencia", "comportamento", "atalhos", "integracoes", "avancado", "sobre" };

        public static int PageIndex(string name)
        {
            name = (name ?? "").ToLowerInvariant();
            for (int i = 0; i < Pages.Length; i++) if (Pages[i] == name || PageNames[i] == name) return i + 1;
            return 0;
        }

        public static string PageAt(int index) { return index >= 1 && index <= Pages.Length ? Pages[index - 1] : null; }

        public void ShowPage(string id)
        {
            if (page == id) return;
            page = id;
            scroller = null;
            Build();
        }

        static string AppVersion
        {
            get { var v = typeof(SettingsWindow).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        void NavItem(Panel nav, string id, string glyph, string text)
        {
            bool sel = page == id;
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            sp.Children.Add(Theme.Glyph(glyph, 16, sel ? Theme.Accent : Theme.Muted));
            var label = Theme.Label(text, 14, sel ? Theme.Text : Theme.Muted, sel);
            label.Margin = new Thickness(14, 0, 0, 1);
            sp.Children.Add(label);
            var b = new Border
            {
                Height = 40,
                CornerRadius = new CornerRadius(Tokens.RadiusControl),
                BorderThickness = new Thickness(Tokens.BorderWidth),
                BorderBrush = sel ? Theme.Solid(Theme.WithA(Theme.AccentColor, 0.55)) : Brushes.Transparent,
                Background = sel ? Theme.Solid(Theme.WithA(Theme.AccentColor, 0.07)) : Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 4),
                Child = sp,
                Cursor = Cursors.Hand,
            };
            Action go = () => { if (page == id) return; page = id; scroller = null; Build(); };
            if (!sel)
            {
                b.MouseEnter += (s, e) => { b.Background = Theme.RowHover; label.Foreground = Theme.Text; };
                b.MouseLeave += (s, e) => { b.Background = Brushes.Transparent; label.Foreground = Theme.Muted; };
            }
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; go(); };
            Theme.Keyboard(b, go);
            nav.Children.Add(b);
        }

        void Changed(bool rebuild = false)
        {
            App.ConfigChanged();
            if (rebuild) Build();
        }

        // Building blocks
        static void Header(Panel p, string title, string subtitle)
        {
            var t = Theme.Heading(title, Tokens.TypeTitle, true);
            t.Margin = new Thickness(0, 4, 0, 6);
            p.Children.Add(t);
            var s = Theme.Label(subtitle, Tokens.TypeBody, Theme.Muted);
            s.Margin = new Thickness(0, 0, 0, Tokens.SpaceSection);
            p.Children.Add(s);
        }

        static StackPanel Group(Panel p, string title = null)
        {
            if (title != null)
            {
                var t = Theme.Heading(title, Tokens.TypeSection, false);
                t.Margin = new Thickness(0, p.Children.Count > 2 ? Tokens.SpaceSection + 4 : 0, 0, Tokens.SpaceItem);
                p.Children.Add(t);
            }
            var rows = new StackPanel();
            p.Children.Add(new Border
            {
                Background = Theme.Panel,
                BorderBrush = Theme.Separator,
                BorderThickness = new Thickness(Tokens.BorderWidth),
                CornerRadius = new CornerRadius(Tokens.RadiusMenu),
                Child = rows,
                Margin = new Thickness(0, 0, 0, Tokens.Space),
            });
            return rows;
        }

        static FrameworkElement Row(StackPanel group, string title, string desc, UIElement control, bool enabled = true)
        {
            if (group.Children.Count > 0)
                group.Children.Add(new Border { Height = 1, Background = Theme.Separator, Margin = new Thickness(18, 0, 18, 0) });
            var grid = new Grid { Margin = new Thickness(18, 13, 18, 13), MinHeight = 40 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            text.Children.Add(Theme.Label(title, Tokens.TypeBody));
            if (!string.IsNullOrEmpty(desc))
            {
                var d = Theme.Label(desc, Tokens.TypeCaption, Theme.Muted);
                d.Margin = new Thickness(0, 2, 0, 0);
                d.LineHeight = Tokens.TypeCaption * 1.5;
                text.Children.Add(d);
            }
            grid.Children.Add(text);
            if (control != null)
            {
                var fe = control as FrameworkElement;
                if (fe != null) fe.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(control, 1);
                grid.Children.Add(control);
                control.IsEnabled = enabled;
            }
            if (!enabled) grid.Opacity = 0.45;
            group.Children.Add(grid);
            return grid;
        }

        void Toggle(StackPanel group, string title, string desc, bool value, Action<bool> set, bool rebuild = false, bool enabled = true)
        {
            var t = new ToggleSwitch(value);
            t.Changed += v => { set(v); Changed(rebuild); };
            Row(group, title, desc, t, enabled);
        }

        void Choice(StackPanel group, string title, string desc, string value, Action<string> set, bool rebuild, params string[] pairs)
        {
            var seg = new Segmented(value, pairs);
            seg.Changed += v => { set(v); Changed(rebuild); };
            Row(group, title, desc, seg);
        }

        void SliderRow(StackPanel group, string title, string desc, int min, int max, int value, string format, Action<int> set)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var slider = new SimpleSlider(220) { Value = (value - min) / (double)(max - min), Step = 1.0 / (max - min) };
            var label = new TextBlock
            {
                Text = string.Format(format, value),
                Width = 64,
                TextAlignment = TextAlignment.Right,
                FontSize = Tokens.TypeBody,
                Foreground = Theme.Text,
                VerticalAlignment = VerticalAlignment.Center,
            };
            slider.ValueChanged += v =>
            {
                int n = (int)Math.Round(min + v * (max - min));
                label.Text = string.Format(format, n);
                set(n);
                Changed();
            };
            sp.Children.Add(slider);
            sp.Children.Add(label);
            Row(group, title, desc, sp);
        }

        static UIElement Keys(params string[] keys)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < keys.Length; i++)
            {
                if (i > 0) sp.Children.Add(new TextBlock { Text = "+", Foreground = Theme.Faint, FontSize = Tokens.TypeCaption, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(new Border
                {
                    Background = Theme.Solid(Tokens.BgRaised),
                    BorderBrush = Theme.Solid(Tokens.BorderActive),
                    BorderThickness = new Thickness(1, 1, 1, 2),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(9, 3, 9, 4),
                    MinWidth = 30,
                    Child = new TextBlock { Text = keys[i], FontSize = Tokens.TypeCaption, FontWeight = FontWeights.SemiBold, Foreground = Theme.Text, TextAlignment = TextAlignment.Center },
                });
            }
            return sp;
        }

        static UIElement Hint(string text)
        {
            return new TextBlock { Text = text, FontSize = Tokens.TypeCaption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
        }

        // Pages
        void PageGeneral(Panel p)
        {
            Header(p, "Geral", "Como o CrystalUI começa e onde a barra fica.");

            var g = Group(p, "Inicialização");
            var startup = new ToggleSwitch(App.StartsWithWindows);
            startup.Changed += v => App.StartsWithWindows = v;
            Row(g, "Iniciar com o Windows", "Abre a barra automaticamente quando você entra no Windows.", startup);
            var hideTb = new ToggleSwitch(cfg.HideTaskbar);
            hideTb.Changed += v => App.SetHideTaskbar(v);
            Row(g, "Ocultar a barra do Windows", "A barra original volta sempre que o CrystalUI fecha.", hideTb);

            g = Group(p, "Posição e tamanho");
            Choice(g, "Posição", "Borda da tela onde a barra flutua.", cfg.Position, v => cfg.Position = v, false, "bottom", "Embaixo", "top", "Em cima");
            bool dock = cfg.Style == "dock";
            if (!dock)
            {
                Choice(g, "Largura", "Flutuante acompanha os ícones; tela inteira ocupa a largura do monitor.", cfg.FullWidth ? "full" : "float",
                       v => cfg.FullWidth = v == "full", true, "float", "Flutuante", "full", "Tela inteira");
                if (cfg.FullWidth)
                    Choice(g, "Alinhamento dos apps", null, cfg.AppsAlign, v => cfg.AppsAlign = v, false, "center", "Centro", "left", "Esquerda");
            }
            SliderRow(g, "Tamanho dos ícones", "A altura da barra acompanha.", dock ? 32 : 20, dock ? 72 : 40, cfg.IconSize, "{0} px", v => cfg.IconSize = v);
            SliderRow(g, "Distância da borda", "Espaço entre a barra e a borda da tela.", 0, 32, cfg.EdgeGap, "{0} px", v => cfg.EdgeGap = v);
        }

        void PageLook(Panel p)
        {
            Header(p, "Aparência", "Personalize o visual da barra.");

            bool dock = cfg.Style == "dock";
            var g = Group(p, "Estilo");
            Choice(g, "Formato", dock ? "Dock no estilo macOS: ícones grandes que crescem sob o cursor, nome do app ao passar o mouse."
                                       : "Barra compacta, com o desfoque do Windows atrás do vidro.",
                   cfg.Style, v =>
                   {
                       cfg.Style = v;
                       // each style starts from its own proportions
                       cfg.IconSize = v == "dock" ? 44 : 24;
                       cfg.CornerRadius = v == "dock" ? 20 : 16;
                       cfg.Indicator = v == "dock" ? "dot" : "line";
                       if (v == "dock") cfg.FullWidth = false;
                   }, true, "dock", "Dock (macOS)", "bar", "Barra compacta");
            if (dock)
                SliderRow(g, "Ampliação", "Quanto os ícones crescem sob o cursor. 0 desliga.", 0, 100, cfg.Magnify, "{0}%", v => cfg.Magnify = v);

            g = Group(p, "Vidro");
            SliderRow(g, "Transparência", "Define a opacidade do vidro." + (dock ? " Padrão: 70%." : " Padrão: 60%."), 30, 100, cfg.Opacity, "{0}%", v => cfg.Opacity = v);
            if (!dock)
                Choice(g, "Desfoque de fundo", "Suaviza o que fica atrás da barra.", cfg.Blur, v => cfg.Blur = v, true,
                       "none", "Nenhum", "soft", "Leve", "strong", "Acrílico");
            SliderRow(g, "Raio de canto", dock ? "Arredondamento do dock. Padrão: 20 px."
                          : cfg.Blur == "none" || !Theme.TransparencyEnabled
                          ? "Arredondamento da barra. Padrão: 16 px."
                          : "Com desfoque, o Windows arredonda até 8 px. Sem desfoque, vale o raio escolhido.",
                      0, 32, cfg.CornerRadius, "{0} px", v => cfg.CornerRadius = v);
            Toggle(g, "Contorno", "Borda fina de 1 px, com a aresta de luz no topo.", cfg.ShowBorder, v => cfg.ShowBorder = v);
            if (!Theme.TransparencyEnabled)
                Row(g, "Efeitos de transparência desligados", "O Windows está com a transparência desativada; a barra usa fundo sólido.",
                    new TextButton("Abrir", () => Shell.Run("ms-settings:colors"), ""));

            g = Group(p, "Cor");
            var accent = new AccentPicker(cfg.Accent);
            accent.Changed += v => { cfg.Accent = v; Changed(true); };
            Row(g, "Cor de destaque", "Usada em seleções e indicadores. Uma por vez.", accent);
            Choice(g, "Indicador de app aberto", "Marca embaixo dos apps em execução.", cfg.Indicator, v => cfg.Indicator = v, false,
                   "line", "Linha", "dot", "Ponto", "none", "Nenhum");

            g = Group(p, "Elementos da barra");
            Toggle(g, "Mostrar relógio", "Exibe o horário na barra. Clique para o calendário.", cfg.ShowClock, v => cfg.ShowClock = v, true);
            Toggle(g, "Mostrar data", "Linha da data embaixo da hora.", cfg.ShowDate, v => cfg.ShowDate = v, false, cfg.ShowClock);
            Toggle(g, "Mostrar o controle de volume", "Clique para o controle; role a roda do mouse para ajustar.", cfg.ShowVolume, v => cfg.ShowVolume = v);
            Toggle(g, "Mostrar rede", "Abre as Configurações Rápidas do Windows.", cfg.ShowNetwork, v => cfg.ShowNetwork = v);
            Toggle(g, "Mostrar bateria", "Só aparece em notebooks.", cfg.ShowBattery, v => cfg.ShowBattery = v);
            Toggle(g, "Mostrar pesquisa", "Botão de pesquisa do Windows.", cfg.ShowSearch, v => cfg.ShowSearch = v);
            Toggle(g, "Mostrar apps em segundo plano", "Seta com os apps que estão na bandeja.", cfg.ShowTray, v => cfg.ShowTray = v);
        }

        void PageBehavior(Panel p)
        {
            Header(p, "Comportamento", "Quando a barra aparece e como ela reage.");

            var g = Group(p, "Visibilidade");
            Choice(g, "Ocultar automaticamente", "A barra some e volta ao encostar o mouse na borda.", cfg.AutoHide, v => cfg.AutoHide = v, true,
                   "never", "Nunca", "maximized", "Com janela maximizada", "always", "Sempre");
            bool canReserve = cfg.AutoHide == "never";
            Toggle(g, "Reservar espaço", canReserve ? "Janelas maximizadas param acima da barra, em vez de passar por baixo."
                                                   : "Indisponível com a ocultação automática ligada.",
                   cfg.ReserveSpace, v => cfg.ReserveSpace = v, false, canReserve);

            g = Group(p, "Menu Iniciar");
            Toggle(g, "Usar o menu Iniciar do CrystalUI", "O botão da barra abre o menu no estilo do CrystalUI, em vez do Iniciar do Windows.",
                   cfg.CustomStart, v => cfg.CustomStart = v, true);
            Toggle(g, "Tecla Windows abre o menu do CrystalUI", "Atalhos como Win+E e Win+L continuam iguais. O Iniciar original fica no botão de energia do menu.",
                   cfg.WinKeyStart, v => cfg.WinKeyStart = v, false, cfg.CustomStart);

            g = Group(p, "Movimento");
            Toggle(g, "Animações", "Transições suaves em menus, indicadores e ocultação.", cfg.Animations, v => cfg.Animations = v, true);
            if (cfg.Style != "dock")
                Toggle(g, "Ampliar ícone ao passar o mouse", "O ícone cresce levemente sob o cursor.", cfg.HoverZoom, v => cfg.HoverZoom = v, false, cfg.Animations);
            Toggle(g, "Animação ao abrir um app", "O ícone sobe e desce uma vez enquanto o app carrega.", cfg.BounceOnLaunch, v => cfg.BounceOnLaunch = v, false, cfg.Animations);
        }

        void PageShortcuts(Panel p)
        {
            Header(p, "Atalhos", "Teclas e gestos que a barra entende.");

            var g = Group(p, "Teclado");
            Row(g, "Devolver a barra do Windows e sair", "Funciona a qualquer momento, mesmo se algo der errado.", Keys("Ctrl", "Alt", "Shift", "R"));
            Row(g, "Abrir estas configurações", "Execute o CrystalUI.exe de novo com a barra aberta.", Hint("CrystalUI.exe"));

            g = Group(p, "Mouse");
            Row(g, "Nova janela de um app", null, Hint("Clique do meio no ícone"));
            Row(g, "Menu do app", "Fixar, desafixar, executar como administrador, fechar.", Hint("Clique direito no ícone"));
            Row(g, "Reordenar apps fixados", null, Hint("Arrastar o ícone"));
            Row(g, "Ajustar o volume", null, Hint("Roda do mouse no volume"));
            Row(g, "Silenciar", null, Hint("Clique do meio no volume"));
            Row(g, "Menu avançado do Windows", null, Hint("Clique direito no logo"));
            Row(g, "Calendário e notificações", null, Hint("Clique no relógio"));
            Row(g, "Menu do CrystalUI", null, Hint("Clique direito na barra"));
        }

        void PageIntegrations(Panel p)
        {
            Header(p, "Integrações", "O que o CrystalUI usa do Windows.");

            var g = Group(p, "Apps fixados");
            Row(g, "Fixados na barra", cfg.Pins.Count + (cfg.Pins.Count == 1 ? " app." : " apps.") + " Traz de volta os fixados da barra do Windows que faltam aqui.",
                new TextButton("Importar da barra do Windows", ImportPins, ""));

            g = Group(p, "Bandeja do Windows");
            Row(g, "Ícones da bandeja", "Mostra a área de notificação original por alguns segundos, para usar o menu de cada ícone.",
                new TextButton("Mostrar", () => { if (App.Dock != null) App.Dock.PeekNativeTray(); }, ""), TaskbarControl.IsHidden);

            g = Group(p, "Configurações do Windows");
            Row(g, "Som", "Dispositivos de saída e entrada.", new TextButton("Abrir", () => Shell.Run("ms-settings:sound"), ""));
            Row(g, "Rede e Internet", null, new TextButton("Abrir", () => Shell.Run("ms-settings:network"), ""));
            Row(g, "Energia e bateria", null, new TextButton("Abrir", () => Shell.Run("ms-settings:powersleep"), ""));
            Row(g, "Cores e transparência", "O vidro da barra depende dos efeitos de transparência do Windows.", new TextButton("Abrir", () => Shell.Run("ms-settings:colors"), ""));
        }

        void ImportPins()
        {
            int added = 0;
            foreach (var pin in Shell.ImportTaskbarPins())
            {
                bool exists = cfg.Pins.Any(c =>
                    (c.Aumid != null && string.Equals(c.Aumid, pin.Aumid, StringComparison.OrdinalIgnoreCase)) ||
                    (c.Target != null && string.Equals(c.Target, pin.Target, StringComparison.OrdinalIgnoreCase)) ||
                    (c.Path != null && string.Equals(c.Path, pin.Path, StringComparison.OrdinalIgnoreCase)));
                if (!exists) { cfg.Pins.Add(pin); added++; }
            }
            Log.Write("imported " + added + " pins");
            Changed(true);
        }

        void PageAdvanced(Panel p)
        {
            Header(p, "Avançado", "Manutenção e sessão.");

            var g = Group(p, "Manutenção");
            Row(g, "Restaurar aparência padrão", "Volta vidro, cores, raio e movimento aos valores do design system.",
                new TextButton("Restaurar", () => { cfg.ResetLook(); Changed(true); }, ""));
            Row(g, "Pasta de configurações", Config.Dir, new TextButton("Abrir", () => Shell.Run(Config.Dir), ""));

            g = Group(p, "Sessão");
            Row(g, "Reiniciar o CrystalUI", "Fecha e abre a barra de novo.", new TextButton("Reiniciar", App.Restart, ""));
            Row(g, "Sair", "Fecha o CrystalUI e devolve a barra do Windows.", new TextButton("Sair", App.Quit, "", "danger"));
        }

        void PageAbout(Panel p)
        {
            var hero = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 10) };
            hero.Children.Add(Brand.Symbol(76, Theme.AccentColor));
            var sep = new Border { Width = 1, Height = 48, Background = Theme.Separator, Margin = new Thickness(22, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
            hero.Children.Add(sep);
            hero.Children.Add(Theme.Wordmark(44));
            p.Children.Add(hero);
            var tag = Theme.Label("Barra de tarefas flutuante e leve para Windows 10 e 11.", Tokens.TypeBody, Theme.Muted);
            tag.Margin = new Thickness(0, 0, 0, Tokens.SpaceSection);
            p.Children.Add(tag);

            var g = Group(p);
            Row(g, "Versão", null, Hint(AppVersion));
            long mem = 0;
            try { using (var proc = Process.GetCurrentProcess()) mem = proc.PrivateMemorySize64; } catch { }
            Row(g, "Memória em uso", "Memória privada do processo da barra.", Hint(Math.Round(mem / 1048576.0) + " MB"));
            Row(g, "Tipografia", "Manrope (SIL Open Font License 1.1) e Segoe UI Variable.", null);
            Row(g, "Identidade visual", "Design System v1.0 · símbolo Crystal C.", null);
        }
    }
}
