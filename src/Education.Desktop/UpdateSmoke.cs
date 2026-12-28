using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Education.Core;

namespace Education.Desktop;

public partial class App
{
    // The interface check: an update that exists only in memory, signed with a key made for this check.
    internal void SampleUpdate(bool on)
    {
        if(!on){Updates=null;window?.UpdateChanged();return;}
        using var key=ECDsa.Create(ECCurve.NamedCurves.nistP256);var file=new UpdateFile("Education.bin",1,new string('0',64));string feed=UpdateFeed.Sign(new("99.0.0","Проверка кнопки обновления.","A check of the update button.",file,file),key);
        var sample=new Updater(new HttpClient(new Answer(feed)),UpdateFolder,i=>i.Windows,AppVersion.Current,null,Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));Task.Run(()=>sample.Check()).GetAwaiter().GetResult();
        Updates=sample;window?.UpdateChanged();
    }
    private sealed class Answer(string text):HttpMessageHandler{protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken stop)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(text)});}
}

public sealed partial class MainWindow
{
    private void UpdateSmoke(Action<string,FrameworkElement?> snapshot)
    {
        static IEnumerable<DependencyObject> Inside(DependencyObject parent){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var next in Inside(child))yield return next;}}
        Button? Find()=>Inside(this).OfType<Button>().SingleOrDefault(b=>Equals(b.Tag,"update-button"));
        ShowHome();UpdateLayout();if(Find()!=null)throw new InvalidOperationException("An update is offered although there is none");
        app.SampleUpdate(true);UpdateLayout();
        try
        {
            foreach(var (name,open) in new (string,Action)[]{("update-home",ShowHome),("update-spaces",ShowSpaces)})
            {
                open();UpdateLayout();var button=Find()??throw new InvalidOperationException("The update button is missing: "+name);
                var place=button.TransformToAncestor(this).TransformBounds(new Rect(button.RenderSize));
                if(place.Height<20||place.Bottom>ActualHeight||place.Right>ActualWidth||place.Top<ActualHeight/2)throw new InvalidOperationException($"The update button is not at the bottom: {name} {place}");
                if(!((string)button.Content).Contains("99.0.0"))throw new InvalidOperationException("The update button does not name the version");snapshot(name,null);
            }
            Navigate("settings");UpdateLayout();if(!Inside(page).OfType<Button>().Any(b=>Equals(b.Tag,"update-button")))throw new InvalidOperationException("The update button is missing in Settings");
        }
        finally{app.SampleUpdate(false);}
        UpdateLayout();if(Find()!=null)throw new InvalidOperationException("The update button stayed");EnterWorkspace(E.CurrentWorkspaceId);
    }
}
