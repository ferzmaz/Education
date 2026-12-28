namespace Education.Core;

public static class Errors
{
    public static string Get(string key,string lang)
    {
        var pair=key switch
        {
            "Escape"=>("Некорректное экранирование символа.","Invalid escape sequence."),
            "Brackets"=>("Проверьте парность скобок и кавычек.","Check matching parentheses and quotes."),
            "EmptyPart"=>("Ответ и каждый перевод должны быть непустыми.","Answers and translations must not be empty."),
            "OneLine"=>("Одна карточка должна занимать одну строку.","Each card must use a single line."),
            "Delimiter"=>("Нужен один разделитель — с пробелами по обеим сторонам.","Use one spaced dash between the answer and the prompt."),
            "NotePosition"=>("Пояснение должно идти после ответа. Укажите полный ответ отдельно.","Put notes after the answer; enter the complete accepted answer separately."),
            "NameRequired"=>("Введите название папки.","Enter a folder name."),
            "NameExists"=>("Папка с таким названием уже существует.","A folder with this name already exists."),
            "EmptyFolder"=>("Сначала добавьте карточки.","Add cards first."),
            "NotDue"=>("Срок ещё не наступил. Доступна свободная тренировка.","Not due yet. Free practice is available."),
            "AnswerRequired"=>("Введите ответ или нажмите «Не помню».","Enter an answer or choose I don't remember."),
            "CompleteRoundFirst"=>("Сначала завершите хотя бы один полный круг.","Complete at least one full round first."),
            "NewerBackup"=>("Версия файла не поддерживается этим приложением.","This file version is not supported."),
            "InvalidBackup"=>("Данные не прошли проверку целостности.","Data failed integrity validation."),
            "DataDirectoryRequired"=>("Рабочую базу открывает только приложение из папки app. Для тестовой сборки или диагностики укажите отдельную папку: --data <путь>.","Only the program in the app folder opens the live database. For a test build or diagnostics pass a separate folder: --data <path>."),
            "LiveDataProtected"=>("Тестовые сборки и диагностика не работают с установленным приложением и его данными. Запустите сборку из другой папки и укажите отдельную папку данных.","Test builds and diagnostics cannot use the installed program or its data. Run a build from another folder with a separate data folder."),
            "SyncVersion"=>("Версии программы на компьютере и телефоне не совпадают. Обновите обе.","The computer and the phone run different versions. Update both."),
            "Cloud" or "CloudRefused"=>("Google не принял запрос. Попробуйте позже. Слова и статистика на устройстве сохранены.","Google did not accept the request. Try again later. Words and statistics on this device are safe."),
            "CloudSignIn"=>("Нужно войти в аккаунт Google ещё раз.","Please sign in to the Google account again."),
            "CloudCancelled"=>("Вход отменён.","Signing in was cancelled."),
            "CloudNoFolder"=>("Google не дал доступ к папке программы. Войдите ещё раз и оставьте разрешение включённым.","Google did not give access to the program's folder. Sign in again and leave the permission switched on."),
            "CloudNetwork" or "CloudGone"=>("Нет связи с Google. Проверьте интернет.","No connection to Google. Check the internet."),
            "UpdateNetwork"=>("Не удалось загрузить обновление. Проверьте интернет и попробуйте ещё раз.","The update could not be loaded. Check the internet and try again."),
            "UpdateDamaged"=>("Файл обновления не прошёл проверку и не будет установлен. Попробуйте позже.","The update file did not pass the check and will not be installed. Try again later."),
            "UpdateSpace"=>("Не хватает места на диске для обновления.","There is not enough disk space for the update."),
            "UpdateBusy"=>("Обновление уже загружается.","The update is already loading."),
            "CloudFull"=>("На Google Диске закончилось место.","The Google Drive is full."),
            "CloudDamaged"=>("Файл обмена в аккаунте повреждён. Он будет создан заново.","The exchange file in the account is damaged. It will be made again."),
            "CameraDenied"=>("Нет доступа к камере. Разрешите его в настройках телефона или введите код вручную.","No camera access. Allow it in the phone settings or type the code."),
            "NoticesDenied"=>("Уведомления для Education запрещены в настройках телефона.","Notifications for Education are off in the phone settings."),
            "PairCode"=>("Код состоит из 12 букв и цифр. Проверьте его на экране компьютера.","The code has 12 letters and digits. Check it on the computer screen."),
            "PairNotFound"=>("Компьютер не найден. Проверьте, что телефон в той же домашней сети, а на компьютере открыта вкладка «Синхронизация».","Computer not found. Check that the phone is in the same home network and the Sync page is open on the computer."),
            "PairDenied"=>("Код не подошёл или уже использован. Покажите на компьютере новый код.","The code is wrong or already used. Show a new code on the computer."),
            "Internal"=>("Компьютер не смог принять данные. Подробности в его журнале.","The computer could not take the data. See its log."),
            _=>("Состояние изменилось. Откройте занятие заново.","The state has changed. Reopen the session.")
        };return lang=="en"?pair.Item2:pair.Item1;
    }
}
