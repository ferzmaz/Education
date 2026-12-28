namespace Education.Core;

public readonly record struct DeliveryResult(bool Accepted,string Error="",uint PlatformId=0);
public interface IReminderSink
{
    bool Available { get; }
    DeliveryResult Send(Folder folder,Notice notice);
}

// Claims are persisted before crossing the platform boundary. Confirmed failures
// can be retried; uncertain crash-time claims remain suppressed to avoid duplicates.
public sealed class ReminderDelivery(Engine engine,IReminderSink sink)
{
    public void Poll()
    {
        while(sink.Available)
        {
            var notice=engine.ClaimDue(1).FirstOrDefault();if(notice==null)return;
            DeliveryResult result;
            try{result=sink.Send(engine.State.Folders.Single(f=>f.Id==notice.FolderId&&!f.Deleted),notice);}
            catch(Exception ex){result=new(false,ex.Message);}
            engine.NoticeResult(notice.Id,result.Accepted,result.Error,result.PlatformId);
        }
    }
}
