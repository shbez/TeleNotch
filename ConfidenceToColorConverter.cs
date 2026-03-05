using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace NativeTele;

public class ConfidenceToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is double confidence)
        {
            if (confidence >= 0.8) return System.Windows.Media.Brushes.Lime;      // High confidence
            if (confidence >= 0.6) return System.Windows.Media.Brushes.Yellow;    // Medium
            if (confidence >= 0.4) return System.Windows.Media.Brushes.Orange;    // Low
            return System.Windows.Media.Brushes.Red;                              // Very Low
        }
        return System.Windows.Media.Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
