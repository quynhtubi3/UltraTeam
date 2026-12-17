#include "network/local_stop_notice.h"
#include <iostream>
using namespace nova::net;
namespace {
void require(bool value){if(!value)throw std::runtime_error("Local stop notice contract failed");}
struct Queue {std::deque<Json> values;std::optional<Json> pop(){if(values.empty())return {};auto result=values.front();values.pop_front();return result;}};
struct Signal {bool open=true,reply=true,fail=false,inputsReleased=false,closeAfterSend=false,wrongSession=false;unsigned sent=0;Queue messages;Json envelope;
    void send(Json value){require(inputsReleased);if(fail)throw std::runtime_error("fixture send failure");++sent;envelope=value;if(reply)messages.values.push_back(Json{{"type","ended"},{"sessionId",wrongSession?Json(std::string(32,'D')):value.at("sessionId")}});if(closeAfterSend)open=false;}
};
struct Cleanup {Signal& signal;~Cleanup(){signal.inputsReleased=true;}};
}
int main(){try{
    Json approval={{"sessionId",std::string(32,'A')},{"nonce",std::string(64,'B')}},pending;
    Signal signal;LocalStopReceipt receipt;std::atomic_bool stop=true;
    try{LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};throw std::runtime_error("synthetic media cancellation");}catch(const std::runtime_error&){}
    require(receipt.sent && receipt.confirmed && signal.sent==1);require(signal.envelope.at("nonce")==approval.at("nonce"));
    signal=Signal{};signal.closeAfterSend=true;receipt={};
    {LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};}
    require(receipt.confirmed && !receipt.confirmationTimedOut); // Queued reply survives EOF.
    signal=Signal{};signal.closeAfterSend=true;receipt={};signal.messages.values.push_back(Json{{"type","other"}});
    {LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};}
    require(receipt.confirmed); // Drain unrelated queued records before EOF too.
    signal=Signal{};signal.closeAfterSend=true;signal.wrongSession=true;receipt={};
    {LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};}
    require(!receipt.confirmed && receipt.connectionClosed); // EOF/wrong identity proves nothing.
    signal=Signal{};receipt={};stop=false;
    {LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};}
    require(!receipt.sent && signal.sent==0); // Network interruption stays resumable.
    stop=true;signal=Signal{};receipt={};pending={{"sessionId",std::string(32,'A')},{"nonce",std::string(64,'C')}};
    {LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};}
    require(receipt.confirmed && signal.envelope.at("nonce")==pending.at("nonce"));
    signal=Signal{};receipt={};signal.reply=false;auto began=std::chrono::steady_clock::now();
    {LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};}
    require(receipt.sent && !receipt.confirmed && receipt.confirmationTimedOut && std::chrono::steady_clock::now()-began<std::chrono::seconds(2));
    signal=Signal{};receipt={};signal.fail=true;
    {LocalStopNotice<Signal> notice(signal,stop,approval,pending,receipt);Cleanup cleanup{signal};}
    require(signal.inputsReleased && !receipt.sent); // Failure cannot bypass local cleanup.
    std::cout<<"LOCAL_STOP_NOTICE_CONTRACTS_PASS cancellation, cleanup ordering, scoped nonce, bounded confirmation; no input or network\n";return 0;
}catch(const std::exception& e){std::cerr<<e.what()<<'\n';return 1;}}
