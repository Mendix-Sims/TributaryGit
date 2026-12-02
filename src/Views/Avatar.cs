using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace TributaryGit.Views
{
    public class Avatar : Control, Models.IAvatarHost
    {
        public static readonly DirectProperty<Avatar, Models.User> UserProperty =
            AvaloniaProperty.RegisterDirect<Avatar, Models.User>(
                nameof(User),
                static o => o.User,
                static (o, v) => o.User = v);

        public Models.User User
        {
            get => _user;
            set => SetAndRaise(UserProperty, ref _user, value);
        }

        public static readonly DirectProperty<Avatar, bool> UseGitHubStyleAvatarProperty =
            AvaloniaProperty.RegisterDirect<Avatar, bool>(
                nameof(UseGitHubStyleAvatar),
                static o => o.UseGitHubStyleAvatar,
                static (o, v) => o.UseGitHubStyleAvatar = v);

        public bool UseGitHubStyleAvatar
        {
            get => _useGitHubStyleAvatar;
            set => SetAndRaise(UseGitHubStyleAvatarProperty, ref _useGitHubStyleAvatar, value);
        }

        public Avatar()
        {
            RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);

            Bind(UseGitHubStyleAvatarProperty, new Binding()
            {
                Mode = BindingMode.OneWay,
                Source = ViewModels.Preferences.Instance,
                Path = "UseGitHubStyleAvatar"
            });
        }

        public override void Render(DrawingContext context)
        {
            if (_user == null)
                return;

            var corner = (float)Math.Max(2, Bounds.Width / 16);
            var rect = new Rect(0, 0, Bounds.Width, Bounds.Height);
            var clip = context.PushClip(new RoundedRect(rect, corner));

            if (_img != null)
            {
                context.DrawImage(_img, rect);
            }
            else
            {
                // Fork-style avatar: up to two initials on a flat, name-derived color.
                var fallback = GetFallbackString(_user.Name);
                var typeface = new Typeface(new FontFamily("Segoe UI,fonts:Inter#Inter"), FontStyle.Normal, FontWeight.Normal);
                var label = new FormattedText(
                    fallback,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    Math.Max(Bounds.Height * (fallback.Length > 1 ? 0.48 : 0.58), 7),
                    Brushes.White);

                var seed = 0;
                foreach (var c in (_user.Name ?? string.Empty))
                    seed = unchecked(seed * 31 + c);

                var bg = new SolidColorBrush(FORK_STYLE_COLORS[(seed & 0x7FFFFFFF) % FORK_STYLE_COLORS.Length]);
                var textOrigin = new Point((Bounds.Width - label.Width) * 0.5, (Bounds.Height - label.Height) * 0.5);
                context.DrawRectangle(bg, null, rect, corner, corner);
                context.DrawText(label, textOrigin);
            }

            clip.Dispose();
        }

        public void OnAvatarResourceChanged(string email, Bitmap image)
        {
            if (email.Equals(_user?.Email, StringComparison.Ordinal))
            {
                _img = image;
                InvalidateVisual();
            }
        }

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);
            Models.AvatarManager.Instance.Subscribe(this);
            ContextRequested += OnContextRequested;
        }

        protected override void OnUnloaded(RoutedEventArgs e)
        {
            base.OnUnloaded(e);
            ContextRequested -= OnContextRequested;
            Models.AvatarManager.Instance.Unsubscribe(this);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == UserProperty)
            {
                if (_user == null)
                    return;

                _img = Models.AvatarManager.Instance.Request(_user.Email, false);
                InvalidateVisual();
            }
            else if (change.Property == UseGitHubStyleAvatarProperty)
            {
                if (_img == null)
                    InvalidateVisual();
            }
        }

        private void OnContextRequested(object sender, ContextRequestedEventArgs e)
        {
            var toplevel = TopLevel.GetTopLevel(this);
            if (toplevel == null)
            {
                e.Handled = true;
                return;
            }

            var refetch = new MenuItem();
            refetch.Icon = this.CreateMenuIcon("Icons.Loading");
            refetch.Header = App.Text("Avatar.Refetch");
            refetch.Click += (_, ev) =>
            {
                if (_user != null)
                    Models.AvatarManager.Instance.Request(_user.Email, true);

                ev.Handled = true;
            };

            var load = new MenuItem();
            load.Icon = this.CreateMenuIcon("Icons.Folder.Open");
            load.Header = App.Text("Avatar.Load");
            load.Click += async (_, ev) =>
            {
                var options = new FilePickerOpenOptions()
                {
                    FileTypeFilter = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }],
                    AllowMultiple = false,
                };

                var selected = await toplevel.StorageProvider.OpenFilePickerAsync(options);
                if (selected.Count == 1)
                {
                    var localFile = selected[0].Path.LocalPath;
                    Models.AvatarManager.Instance.SetFromLocal(_user.Email, localFile);
                }

                ev.Handled = true;
            };

            var saveAs = new MenuItem();
            saveAs.Icon = this.CreateMenuIcon("Icons.Save");
            saveAs.Header = App.Text("SaveAs");
            saveAs.Click += async (_, ev) =>
            {
                var options = new FilePickerSaveOptions();
                options.Title = App.Text("SaveAs");
                options.DefaultExtension = ".png";
                options.FileTypeChoices = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }];

                var storageFile = await toplevel.StorageProvider.SaveFilePickerAsync(options);
                if (storageFile != null)
                {
                    var saveTo = storageFile.Path.LocalPath;
                    await using (var writer = File.Create(saveTo))
                    {
                        if (_img != null)
                        {
                            _img.Save(writer);
                        }
                        else
                        {
                            var pixelSize = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
                            var dpi = new Vector(96, 96);

                            using (var rt = new RenderTargetBitmap(pixelSize, dpi))
                            using (var ctx = rt.CreateDrawingContext())
                            {
                                Render(ctx);
                                rt.Save(writer);
                            }
                        }
                    }
                }

                ev.Handled = true;
            };

            var menu = new ContextMenu();
            menu.Items.Add(refetch);
            menu.Items.Add(load);
            menu.Items.Add(new MenuItem() { Header = "-" });
            menu.Items.Add(saveAs);

            menu.Open(this);
        }

        private string GetFallbackString(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "?";

            var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var chars = new List<char>();
            foreach (var part in parts)
                chars.Add(part[0]);

            if (chars.Count >= 2 && char.IsAsciiLetterOrDigit(chars[0]) && char.IsAsciiLetterOrDigit(chars[1]))
                return string.Format("{0}{1}", char.ToUpperInvariant(chars[0]), char.ToUpperInvariant(chars[1])); // Fork style: first two initials

            return name.Substring(0, 1).ToUpperInvariant();
        }

        private static readonly Color[] FORK_STYLE_COLORS = [
            Color.FromRgb(0x5F, 0xD7, 0x71), // green
            Color.FromRgb(0xFA, 0xB5, 0x55), // orange
            Color.FromRgb(0xFF, 0x5B, 0x6F), // red
            Color.FromRgb(0x3E, 0xA5, 0xFF), // blue
            Color.FromRgb(0xB0, 0x7C, 0xF0), // purple
            Color.FromRgb(0x2E, 0xC4, 0xB6), // teal
            Color.FromRgb(0xF0, 0x7C, 0xC4), // pink
        ];


        private Models.User _user = null;
        private bool _useGitHubStyleAvatar = false;
        private Bitmap _img = null;
    }
}
