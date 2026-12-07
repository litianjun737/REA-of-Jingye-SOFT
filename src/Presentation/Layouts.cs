using System.Windows.Controls;
using System.Windows.Markup;

namespace Shixu
{
    /// <summary>按资源名加载 XAML 布局，窗口之间不再互相引用。</summary>
    public static class Layouts
    {
        public static Grid Load(string name)
        {
            using (var stream = typeof(Layouts).Assembly.GetManifestResourceStream(name))
                return (Grid)XamlReader.Load(stream);
        }
    }
}
