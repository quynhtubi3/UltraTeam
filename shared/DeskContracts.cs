namespace ThreeTView.Support;

public sealed record Agent(int Id,string Name,double Average,int Votes,string? Customer,DateTimeOffset? Started,int Waiting);
public sealed record Review(int Stars,string Comment,DateTimeOffset Date);
public sealed record ChatLine(bool Staff,string Text,DateTimeOffset At);
public sealed record Job(Guid Id,string CustomerId,string Account,string Requester,string Content,string Machine,string Address,
    int StaffId,string StaffName,bool Automatic,DateTimeOffset Requested,DateTimeOffset? Started=null,
    DateTimeOffset? Ended=null,int? Stars=null,string Comment="",DateTimeOffset? Rated=null,bool Cancelled=false)
{
    public long Seconds => Started.HasValue && Ended.HasValue ? Math.Max(0,(long)(Ended.Value-Started.Value).TotalSeconds) : 0;
}
public sealed record DeskCommand(string Action,Guid Id=default,int StaffId=0,string Text="",int Stars=0,string Machine="",string Nonce="");
public sealed record DeskView(DateTimeOffset Now,Agent[] Agents,Job[] Jobs,ChatLine[] Lines,Review[]? Reviews=null,
    string? Error=null,string? ShareKey=null,string? ShareBox=null,string? ShareNonce=null);
