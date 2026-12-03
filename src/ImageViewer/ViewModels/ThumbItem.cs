using System.ComponentModel;
using System.Windows.Media.Imaging;
using ImageViewer.Models;

namespace ImageViewer.ViewModels
{
    /// <summary>缩略图栏的一项：延迟加载的小图 + 文件名。</summary>
    public sealed class ThumbItem : INotifyPropertyChanged
    {
        private BitmapSource _thumb;

        public ThumbItem(ImageEntry entry)
        {
            Entry = entry;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public ImageEntry Entry { get; }

        public string DisplayName
        {
            get { return Entry == null ? string.Empty : Entry.FileName; }
        }

        public BitmapSource Thumb
        {
            get
            {
                return _thumb;
            }

            set
            {
                if (ReferenceEquals(_thumb, value))
                {
                    return;
                }

                _thumb = value;
                PropertyChangedEventHandler handler = PropertyChanged;
                if (handler != null)
                {
                    handler(this, new PropertyChangedEventArgs("Thumb"));
                }
            }
        }
    }
}
