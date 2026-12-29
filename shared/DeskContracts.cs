namespace ThreeTView.Support;

public sealed record Agent(int Id,string Name,double Average,int Votes,string? Customer,DateTimeOffset? Started,int Waiting,string? Avatar=null);
public sealed record Review(int Stars,string Comment,DateTimeOffset Date);
public sealed record ChatLine(bool Staff,string Text,DateTimeOffset At,int SenderId=0,string Sender="");
public sealed record Member(int Id,string Name,DateTimeOffset Joined,string From="");
public sealed record StaffDecline(int StaffId,DateTimeOffset At,string Content);
// Automatic is the persisted protocol flag for requests without a named recipient.
public sealed record Job(Guid Id,string CustomerId,string Account,string Requester,string Content,string Machine,string Address,
    int StaffId,string StaffName,bool Automatic,DateTimeOffset Requested,DateTimeOffset? Started=null,
    DateTimeOffset? Ended=null,int? Stars=null,string Comment="",DateTimeOffset? Rated=null,bool Cancelled=false,string? OriginalContent=null,StaffDecline[]? Declines=null,
    string Source="3TCloud",string AccountCode="",Member[]? Members=null,int Invite=0,int Inviter=0,ChatLine[]? Transcript=null,string CloudDatabase="",PickupDecision[]? PickupHistory=null,int Unread=0)
{
    public long Seconds => Started.HasValue && Ended.HasValue ? Math.Max(0,(long)(Ended.Value-Started.Value).TotalSeconds) : 0;
}
public sealed record PickupDecision(int StaffId,string Name,bool Accepted,DateTimeOffset At);
public sealed record PickupOffer(Guid RequestId,int StaffId,Guid Token,DateTimeOffset? At=null);
public sealed record MediaOffer(Guid Token,int StaffId,bool Audio,DateTimeOffset Until,string? Challenge=null,bool GroupInvite=false);
public sealed record DeskCommand(string Action,Guid Id=default,int StaffId=0,string Text="",int Stars=0,string Machine="",string Nonce="",int Skip=0,Guid ReadJob=default,int ReadThrough=0,Guid OfferId=default,bool WithAudio=false,int? CategoryId=null,Guid? FocusJob=null);
public sealed record ThreadSummary(Guid Id,string Subject,string Requester,string Team,DateTimeOffset Ended,int? Stars,int FinalStaffId=0,DateTimeOffset? Started=null,string? Category=null);
public sealed record SupportCategory(int Id,string Name);
public sealed record DeskView(DateTimeOffset Now,Agent[] Agents,Job[] Jobs,ChatLine[] Lines,Review[]? Reviews=null,
    string? Error=null,string? ShareKey=null,string? ShareBox=null,string? ShareNonce=null,bool Declined=false,int Self=0,string? ShareBy=null,ThreadSummary[]? History=null,string? Scope=null,long RatingRevision=0,Guid? RatedRequest=null,int LastSequence=0,int PeerReadThrough=0,MediaOffer? Media=null,Job[]? OtherWaiting=null,PickupOffer[]? Pickups=null,string? RatingComment=null,SupportCategory[]? Categories=null,Guid? ClassifiedRequest=null,Guid? FocusJob=null,PickupDecision[]? Decisions=null,DateTimeOffset? Requested=null);
