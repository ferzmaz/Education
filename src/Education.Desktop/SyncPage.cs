using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

using Education.Core;

namespace Education.Desktop;

public sealed partial class MainWindow
{
    private string syncSignature="";
    private string SyncSignature()=>string.Join('|',app.Sync?.Running,app.Sync?.Code,app.SyncAllowed,app.SyncError,app.SigningIn,app.SyncSettings.Cloud,app.SyncSettings.Account,app.Cloud?.State,app.Cloud?.OtherName,app.Cloud?.Telling,string.Join(',',app.SyncSettings.Devices.Select(d=>d.Id+d.Name)));
    // The phone asks every few seconds: the page is drawn again only when something visible is different.
    public void SyncChanged(){if(screen=="sync"&&SyncSignature()!=syncSignature)Render();}
    private void OpenSync(){if(workspaceOpen){Navigate("sync");return;}FlushDraft();screen="sync";Render();}
    // The phone changed the data. The place on the screen stays if it still exists.
    public void ShowSynced()
    {
        if(workspaceOpen&&!E.State.Workspaces.Any(w=>w.Id==E.CurrentWorkspaceId)){ShowSpaces();return;}
        bool Lost(Guid? id)=>id is Guid at&&!E.State.Library.Any(n=>n.Id==at&&!n.Deleted);
        if(Lost(folderId)||Lost(topicId)||screen=="study"&&!E.State.Sessions.Any(s=>s.Id==sessionId)){ShowHome();return;}
        if(screen is "sync" or "settings"&&!workspaceOpen){SyncChanged();return;}
        int caret=answerBox?.CaretIndex??0;string typed=answerBox?.Text??"";Render();if(answerBox!=null&&answerBox.Text==typed)answerBox.CaretIndex=caret;
    }
    private static UIElement QrPicture(string text)
    {
        using var maker=new QRCoder.QRCodeGenerator();using var code=maker.CreateQrCode(text,QRCoder.QRCodeGenerator.ECCLevel.M);var dots=code.ModuleMatrix;var shape=new GeometryGroup{FillRule=FillRule.Nonzero};
        for(int y=0;y<dots.Count;y++)for(int x=0;x<dots.Count;x++)if(dots[y][x]){int from=x;while(x+1<dots.Count&&dots[y][x+1])x++;shape.Children.Add(new RectangleGeometry(new Rect(from,y,x-from+1,1.02)));}
        shape.Freeze();return new Border{Background=Brushes.White,CornerRadius=new CornerRadius(12),Padding=new Thickness(4),Width=264,Height=264,HorizontalAlignment=HorizontalAlignment.Left,Child=new System.Windows.Shapes.Path{Data=shape,Fill=Brushes.Black,Stretch=Stretch.Uniform}};
    }
    private void SyncPage()
    {
        syncSignature=SyncSignature();var host=app.Sync;var settings=app.SyncSettings;bool on=settings.Enabled||app.SyncSample;string code=host?.Code??"";
        Header(T("Синхронизация","Sync"),T("Одни и те же слова, занятия, статистика и сроки на компьютере и телефоне.","The same words, sessions, statistics and dates on the computer and the phone."));
        var body=new StackPanel{MaxWidth=860,HorizontalAlignment=HorizontalAlignment.Left};page.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        StackPanel Part(string ru,string en){var part=new StackPanel();var title=Text(T(ru,en),20);title.FontWeight=FontWeights.SemiBold;part.Children.Add(title);body.Children.Add(Theme.Panel(part));return part;}
        void Points(StackPanel to,bool numbers,params (string Ru,string En)[] lines)
        {
            for(int i=0;i<lines.Length;i++)
            {
                var row=new Grid{Margin=new Thickness(0,0,0,6)};row.ColumnDefinitions.Add(new(){Width=new GridLength(28)});row.ColumnDefinitions.Add(new());
                row.Children.Add(Text(numbers?i+1+".":"•",14,Theme.Accent));var text=Text(T(lines[i].Ru,lines[i].En),14);Grid.SetColumn(text,1);row.Children.Add(text);to.Children.Add(row);
            }
        }
        Button Async(string ru,string en,Func<Task> action){Button b=null!;b=Btn(ru,en,async()=>{b.IsEnabled=false;try{await action();}catch(Exception ex){app.Log(ex);Dialogs.Info(this,T("Не удалось выполнить действие","Action failed"),app.ErrorText(ex));}finally{if(screen=="sync")Render();}});return b;}

        void Left(StackPanel to,Button b){b.HorizontalAlignment=HorizontalAlignment.Left;to.Children.Add(b);}
        body.Children.Add(Text(T("Есть два способа. Можно включить любой или оба: дома обмен пойдёт напрямую, вне дома через аккаунт.","There are two ways. Use either or both: at home the exchange goes directly, elsewhere through the account."),14,Theme.Muted));
        var account=Part("Через аккаунт Google","Through a Google account");
        if(settings.Cloud||app.SyncSample)
        {
            if(settings.Account.Length>0)account.Children.Add(Text(settings.Account,16));
            string state=app.Cloud?.State switch
            {
                CloudState.Done=>T("Работает. Телефон с тем же аккаунтом получит всё сам.","Working. A phone with the same account receives everything by itself."),
                CloudState.Offline=>T("Сейчас нет связи с Google. Обмен продолжится сам.","No connection to Google now. The exchange will continue by itself."),
                CloudState.SignIn=>Errors.Get("CloudSignIn",E.State.Settings.Language),CloudState.Full=>Errors.Get("CloudFull",E.State.Settings.Language),CloudState.Failed=>T("Обмен не удался. Программа попробует ещё раз.","The exchange failed. The program will try again."),
                CloudState.Other=>T("С этим аккаунтом уже работает другой компьютер: ","Another computer already works with this account: ")+app.Cloud.OtherName+T(". Главным может быть только один.",". Only one can be the main one."),_=>T("Соединяюсь с Google…","Connecting to Google…")
            };
            account.Children.Add(Text(state,14,app.Cloud?.State is CloudState.SignIn or CloudState.Full or CloudState.Failed or CloudState.Other?Theme.Bad:Theme.Muted));
            if(app.Cloud is {Telling:true})account.Children.Add(Text(T("Отключение телефона ещё не записано в аккаунт. Не закрывайте Education, пока эта строка не исчезнет.","The disconnection of the phone is not written to the account yet. Keep Education open until this line disappears."),14,Theme.Bad));
            if(app.SigningIn){account.Children.Add(Text(T("Продолжите вход в браузере.","Continue in the browser."),14,Theme.Muted));Left(account,Btn("Отменить вход","Cancel signing in",app.CancelSignIn));}
            else if(app.Cloud?.State==CloudState.SignIn)Left(account,Primary(Async("Войти ещё раз","Sign in again",app.SignInCloud)));
            else if(app.Cloud?.State==CloudState.Other)Left(account,Async("Сделать этот компьютер главным","Make this computer the main one",async()=>{if(Dialogs.Ask(this,T("Сделать этот компьютер главным?","Make this computer the main one?"),T("Телефон будет обмениваться с ним. На телефоне программа спросит, соединить ли данные.","The phone will exchange with it. The phone will ask whether to join the data.")))await app.CloudTurn(true);}));
            else Left(account,Async("Обменяться сейчас","Exchange now",()=>app.CloudTurn()));
            Left(account,Async("Выйти из аккаунта","Sign out",async()=>{if(!Dialogs.Ask(this,T("Выйти из аккаунта?","Sign out?"),T("Слова и статистика останутся и здесь, и на телефоне. Обмен через аккаунт прекратится.","Words and statistics stay both here and on the phone. The exchange through the account stops.")))return;await app.SignOutCloud();}));
        }
        else
        {
            account.Children.Add(Text(T("Работает везде, где есть интернет. Компьютер и телефон не обязаны быть включены одновременно. Копия слов и статистики хранится в скрытой папке на вашем Google Диске. Других файлов программа не видит.","Works wherever there is internet. The computer and the phone do not have to be on at the same time. A copy of words and statistics is kept in a hidden folder on your Google Drive. The program sees no other files."),14,Theme.Muted));
            if(!app.CloudReady)account.Children.Add(Text(T("В этой сборке вход через Google ещё не настроен.","Signing in with Google is not set up in this build yet."),14,Theme.Muted));
            else if(app.SigningIn){account.Children.Add(Text(T("Продолжите вход в браузере.","Continue in the browser."),14,Theme.Muted));Left(account,Btn("Отменить вход","Cancel signing in",app.CancelSignIn));}
            else{var enter=Primary(Async("Войти через Google","Sign in with Google",app.SignInCloud));enter.Tag="cloud-enter";Left(account,enter);account.Children.Add(Text(T("Потом войдите в тот же аккаунт на телефоне: «Обмен» → «Войти через Google».","Then sign in to the same account on the phone: Sync → Sign in with Google."),13,Theme.Muted));}
        }
        foreach(var device in settings.Devices.ToList())
        {
            var phone=Part(device.Name,device.Name);string Last()=>device.LastAt==0?T("Обмена ещё не было.","No exchange yet."):T("Последняя связь: ","Last contact: ")+LocalTime(device.LastAt)+(E.Now-device.LastAt<30000?T(" · на связи"," · connected"):"");
            var last=Text(Last(),14,Theme.Muted);phone.Children.Add(last);liveTexts.Add((last,Last));
            Left(phone,Btn("Отключить телефон","Disconnect phone",()=>{if(!Dialogs.Ask(this,T("Отключить телефон?","Disconnect the phone?"),T("Слова и статистика останутся и здесь, и на телефоне. Обмен прекратится.","Words and statistics stay both here and on the phone. The exchange stops.")))return;app.RemovePhone(device.Id);Render();}));
        }
        if(!on)
        {
            var start=Part("По домашней сети","Over the home network");
            start.Children.Add(Text(T("Обмен идёт напрямую по домашней сети. Интернет и аккаунт не нужны. При включении Windows один раз спросит разрешение на доступ из домашней сети.","The exchange goes directly over the home network. No internet or account is needed. When you switch it on, Windows asks once for permission to be reached from the home network."),14,Theme.Muted));
            var enable=Primary(Async("Включить обмен по домашней сети","Switch on the home network",()=>app.EnableSync(true)));enable.HorizontalAlignment=HorizontalAlignment.Left;enable.Tag="sync-enable";start.Children.Add(enable);
        }
        else
        {
            if(app.SyncError.Length>0){var broken=Part("Синхронизация не работает","Sync is not working");broken.Children.Add(Text(app.SyncError,14,Theme.Bad));broken.Children.Add(Async("Попробовать ещё раз","Try again",()=>app.EnableSync(true)));}
            else if(app.SyncAllowed==false&&!app.SyncSample)
            {
                var closed=Part("Windows не пускает телефон","Windows does not let the phone in");
                closed.Children.Add(Text(T("Разрешите доступ к Education из домашней сети. Windows спросит подтверждение. Прежние запреты Windows для Education будут сняты.","Allow Education to be reached from the home network. Windows asks for confirmation. Earlier Windows blocks for Education are removed."),14,Theme.Muted));
                closed.Children.Add(Primary(Async("Разрешить доступ","Allow access",app.AllowSync)));
            }
            var connect=Part(settings.Devices.Count==0?"Подключить телефон":"Подключить ещё один телефон",settings.Devices.Count==0?"Connect the phone":"Connect another phone");
            if(code.Length==0)
            {
                connect.Children.Add(Text(T("Код действует 10 минут и подходит один раз.","The code works once, for 10 minutes."),14,Theme.Muted));
                var show=Btn("Показать код","Show code",()=>{host!.OpenCode();Render();});if(settings.Devices.Count==0)Primary(show);show.HorizontalAlignment=HorizontalAlignment.Left;connect.Children.Add(show);
            }
            else
            {
                var row=new Grid{Margin=new Thickness(0,8,0,0)};row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new());
                var picture=QrPicture(host!.Link());AutomationProperties.SetName(picture,T("Код для телефона","Code for the phone"));row.Children.Add(picture);
                var steps=new StackPanel{Margin=new Thickness(24,0,0,0)};Grid.SetColumn(steps,1);row.Children.Add(steps);
                Points(steps,true,("Установите Education на телефон.","Install Education on the phone."),("Подключите телефон к домашнему Wi-Fi.","Connect the phone to the home Wi-Fi."),("В телефоне откройте «Обмен» и нажмите «Сканировать код».","On the phone open Sync and press Scan the code."));
                steps.Children.Add(Text(T("Или введите код вручную:","Or type the code:"),13,Theme.Muted));var number=BigText(SyncWire.ShowCode(code),22);number.FontFamily=Theme.Font;steps.Children.Add(number);
                steps.Children.Add(Text(T("Код действует 10 минут и подходит один раз.","The code works once, for 10 minutes."),13,Theme.Muted));connect.Children.Add(row);
            }
        }
        string package=System.IO.Path.Combine(AppContext.BaseDirectory,"phone","Education.apk");
        if(File.Exists(package))
        {
            var install=Part("Программа для телефона","The phone program");Points(install,true,("Отправьте файл Education.apk на телефон с Android: например, себе в Telegram или по кабелю.","Send the file Education.apk to your Android phone: for example to yourself in Telegram or by cable."),("Откройте файл на телефоне и разрешите установку, если телефон спросит.","Open the file on the phone and allow the installation if asked."),("При первом запуске разрешите уведомления, чтобы приходили напоминания.","On the first start allow notifications so that reminders arrive."));
            var show=Btn("Показать файл","Show the file",()=>System.Diagnostics.Process.Start("explorer.exe","/select,\""+package+"\"")?.Dispose());show.HorizontalAlignment=HorizontalAlignment.Left;install.Children.Add(show);
        }
        var how=Part("Как это работает","How it works");
        Points(how,false,("Обмен идёт сам, когда Education запущен здесь (достаточно значка возле часов). По домашней сети — сразу, через аккаунт — примерно за минуту.","The exchange runs by itself while Education is running here (the icon next to the clock is enough). Over the home network at once, through the account within about a minute."),
            ("Если компьютер выключен, занятия с телефона подождут в аккаунте. Без интернета они подождут на самом телефоне.","If the computer is off, sessions from the phone wait in the account. Without internet they wait on the phone itself."),
            ("Повторили на телефоне — здесь это тоже засчитано, а следующий срок у обоих один.","A review done on the phone also counts here, and both have the same next date."),
            ("Если повторить одно и то же на обоих до обмена, в истории останутся оба занятия, а интервал сдвинется на один шаг.","If you do the same review on both before an exchange, both sessions stay in the history and the interval moves one step."),
            ("Если одну карточку исправить на обоих до обмена, останется более поздняя версия.","If you correct the same card on both before an exchange, the later version stays."),
            ("Оформление и язык у каждого устройства свои.","Each device keeps its own look and language."),
            ("По домашней сети данные идут зашифрованными и не выходят из неё. Через аккаунт они лежат на вашем Google Диске под защитой Google, без дополнительного шифрования Education.","Over the home network data is encrypted and does not leave it. Through the account it is kept on your Google Drive, protected by Google, without additional encryption by Education."));
        var help=Part("Если не соединяется по домашней сети","If the home network does not connect");
        Points(help,false,("Телефон должен быть в домашнем Wi-Fi, а не в мобильной или гостевой сети.","The phone must use the home Wi-Fi, not mobile data or a guest network."),("Выключите VPN на телефоне и на компьютере.","Switch off VPN on the phone and on the computer."),("Сон компьютера останавливает обмен до пробуждения.","A sleeping computer stops the exchange until it wakes up."));
        if(on){var off=Async("Выключить обмен по домашней сети","Switch off the home network",()=>app.EnableSync(false));off.HorizontalAlignment=HorizontalAlignment.Left;body.Children.Add(off);}
    }
}
