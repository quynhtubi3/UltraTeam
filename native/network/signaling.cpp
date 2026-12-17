#include "signaling.h"
#ifdef NOVA_TURN_TLS_PILOT
#include "relay_pilot.h"
#endif
#include "ownership.h"
#include "async_winhttp.h"
#include <wincrypt.h>
#include <bcrypt.h>
namespace nova::net {
namespace {
void winCheck(BOOL ok,const char* operation){if(!ok)throw Error(HRESULT_FROM_WIN32(GetLastError()),operation);}
void close(HINTERNET& value){if(value){if(WinHttpCloseHandle(value))++httpClosed;else ++httpCloseFailures;value=nullptr;}}
// A private test CA is scoped to this connection, never installed in an OS trust store.
// Every chain, validity, server-auth EKU and SSL hostname check must succeed before registration.
void verifyPrivateChain(PCCERT_CONTEXT certificate,const std::wstring& host,const std::wstring& rootFile) {
    std::ifstream input(std::filesystem::path(rootFile),std::ios::binary|std::ios::ate);
    if(!input || input.tellg()<=0 || input.tellg()>65536)throw std::runtime_error("Invalid provisioned CA file");
    std::vector<BYTE> root(static_cast<size_t>(input.tellg()));input.seekg(0);input.read(reinterpret_cast<char*>(root.data()),root.size());
    if(!input)throw std::runtime_error("Cannot read provisioned CA");
    HCERTSTORE store=CertOpenStore(CERT_STORE_PROV_MEMORY,0,0,0,nullptr);
    winCheck(store!=nullptr,"Open provisioned CA");
    if(!CertAddEncodedCertificateToStore(store,X509_ASN_ENCODING,root.data(),static_cast<DWORD>(root.size()),CERT_STORE_ADD_NEW,nullptr)) {
        auto error=GetLastError();CertCloseStore(store,0);throw Error(HRESULT_FROM_WIN32(error),"Provisioned CA certificate");
    }
    CERT_CHAIN_ENGINE_CONFIG configuration{};configuration.cbSize=sizeof(configuration);configuration.hExclusiveRoot=store;
    HCERTCHAINENGINE engine=nullptr;PCCERT_CHAIN_CONTEXT chain=nullptr;
    try {
        winCheck(CertCreateCertificateChainEngine(&configuration,&engine),"Private CA chain engine");
        CERT_CHAIN_PARA parameters{};parameters.cbSize=sizeof(parameters);
        LPSTR usage=const_cast<LPSTR>(szOID_PKIX_KP_SERVER_AUTH);
        parameters.RequestedUsage.dwType=USAGE_MATCH_TYPE_AND;
        parameters.RequestedUsage.Usage.cUsageIdentifier=1;parameters.RequestedUsage.Usage.rgpszUsageIdentifier=&usage;
        winCheck(CertGetCertificateChain(engine,certificate,nullptr,certificate->hCertStore,&parameters,0,nullptr,&chain),"TLS certificate chain");
        SSL_EXTRA_CERT_CHAIN_POLICY_PARA ssl{};ssl.cbSize=sizeof(ssl);ssl.dwAuthType=AUTHTYPE_SERVER;ssl.pwszServerName=const_cast<LPWSTR>(host.c_str());
        CERT_CHAIN_POLICY_PARA policy{};policy.cbSize=sizeof(policy);policy.pvExtraPolicyPara=&ssl;
        CERT_CHAIN_POLICY_STATUS status{};status.cbSize=sizeof(status);
        winCheck(CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL,chain,&policy,&status),"TLS SSL policy");
        if(status.dwError || chain->TrustStatus.dwErrorStatus)throw std::runtime_error("TLS certificate chain/hostname validation failed; credentials not sent");
    } catch(...) {if(chain)CertFreeCertificateChain(chain);if(engine)CertFreeCertificateChainEngine(engine);CertCloseStore(store,0);throw;}
    if(chain)CertFreeCertificateChain(chain);if(engine)CertFreeCertificateChainEngine(engine);CertCloseStore(store,0);
}
}
Signaling::Signaling(const Json& config,ResourceAudit* audit,const Json* proof):audit_(audit) {
    try {
        host_=config.at("role")=="host";hostSlot_=config.value("hostSlot",-1);
        std::string url=config.at("url");if(url.rfind("wss://",0)!=0)throw std::runtime_error("Authenticated TLS WSS required");
        auto https=wide("https://"+url.substr(6));URL_COMPONENTS parts{};parts.dwStructSize=sizeof(parts);
        parts.dwHostNameLength=parts.dwUrlPathLength=parts.dwExtraInfoLength=parts.dwUserNameLength=parts.dwPasswordLength=static_cast<DWORD>(-1);
        winCheck(WinHttpCrackUrl(https.c_str(),0,0,&parts),"Parse signaling URL");
        if(parts.dwUserNameLength || parts.dwPasswordLength)throw std::runtime_error("Credentials in URL forbidden");
        std::wstring host(parts.lpszHostName,parts.dwHostNameLength),path(parts.lpszUrlPath,parts.dwUrlPathLength);
        if(parts.dwExtraInfoLength)path.append(parts.lpszExtraInfo,parts.dwExtraInfoLength);
        session_=WinHttpOpen(L"3TViewer/0.2",WINHTTP_ACCESS_TYPE_NO_PROXY,nullptr,nullptr,WINHTTP_FLAG_ASYNC);winCheck(session_!=nullptr,"WinHttpOpen");++httpOpened;
        if(audit_)audit_->sample("signaling_open");
        winCheck(WinHttpSetTimeouts(session_,5000,5000,5000,1000),"Signaling timeouts");
        if(audit_)audit_->sample("signaling_timeouts");
        connection_=WinHttpConnect(session_,host.c_str(),parts.nPort,0);winCheck(connection_!=nullptr,"WinHttpConnect");++httpOpened;
        if(audit_)audit_->sample("signaling_connect");
        request_=WinHttpOpenRequest(connection_,L"GET",path.c_str(),nullptr,nullptr,nullptr,WINHTTP_FLAG_SECURE);winCheck(request_!=nullptr,"WinHttpOpenRequest");++httpOpened;
        if(audit_)audit_->sample("signaling_request");
        DWORD policy=WINHTTP_AUTOLOGON_SECURITY_LEVEL_HIGH;
        winCheck(WinHttpSetOption(request_,WINHTTP_OPTION_AUTOLOGON_POLICY,&policy,sizeof(policy)),"Disable automatic Windows credential disclosure");
        DWORD disabled=WINHTTP_DISABLE_COOKIES|WINHTTP_DISABLE_REDIRECTS;
        winCheck(WinHttpSetOption(request_,WINHTTP_OPTION_DISABLE_FEATURE,&disabled,sizeof(disabled)),"Disable signaling cookies/redirects");
        // Public deployments use WinHTTP's normal OS trust policy plus a leaf pin.
        // Private local tests perform the same SSL chain policy against an explicitly provisioned CA.
        // A pin set lets an operator deploy the next certificate before the current
        // one expires without rejecting already-installed clients.
        std::vector<std::string> pins;
        if(config.contains("certificatePins")) {
            if(!config["certificatePins"].is_array())throw std::runtime_error("Certificate pin set invalid");
            for(const auto& entry:config["certificatePins"]) {if(!entry.is_string())throw std::runtime_error("Certificate pin invalid");pins.push_back(entry.get<std::string>());}
        }
        if(pins.empty())pins.push_back(config.at("certificateSha256").get<std::string>());
        if(pins.empty() || pins.size()>4)throw std::runtime_error("One to four SHA256 certificate pins required");
        for(const auto& pin:pins)if(pin.size()!=64 || pin.find_first_not_of("0123456789abcdefABCDEF")!=std::string::npos)throw std::runtime_error("Invalid certificate pin");
        auto privateRoot=config.value("trustedRootFile",std::string{});
        if(!privateRoot.empty()) {
            DWORD flags=SECURITY_FLAG_IGNORE_UNKNOWN_CA;
            winCheck(WinHttpSetOption(request_,WINHTTP_OPTION_SECURITY_FLAGS,&flags,sizeof(flags)),"Private CA deferred chain validation");
        }
        winCheck(WinHttpSetOption(request_,WINHTTP_OPTION_UPGRADE_TO_WEB_SOCKET,nullptr,0),"WebSocket upgrade");
        // Only an unauthenticated upgrade request precedes pin validation. No device token in headers/cookies.
        requestIo_=std::make_shared<AsyncHttpState>();const auto requestContext=attachAsyncHttp(request_,requestIo_);
        requestIo_->beginHandshake(WINHTTP_CALLBACK_STATUS_SENDREQUEST_COMPLETE);
        winCheck(WinHttpSendRequest(request_,nullptr,0,nullptr,0,0,requestContext),"TLS signaling request");
        check(HRESULT_FROM_WIN32(requestIo_->wait(AsyncHttpState::Operation::Handshake,5000)),"TLS signaling request completion");
        requestIo_->beginHandshake(WINHTTP_CALLBACK_STATUS_HEADERS_AVAILABLE);
        winCheck(WinHttpReceiveResponse(request_,nullptr),"TLS signaling response");
        check(HRESULT_FROM_WIN32(requestIo_->wait(AsyncHttpState::Operation::Handshake,5000)),"TLS signaling response completion");
        if(audit_)audit_->sample("signaling_tls_response");
        PCCERT_CONTEXT certificate=nullptr;DWORD size=sizeof(certificate);
        winCheck(WinHttpQueryOption(request_,WINHTTP_OPTION_SERVER_CERT_CONTEXT,&certificate,&size),"Server certificate");
        try {if(!privateRoot.empty())verifyPrivateChain(certificate,host,wide(privateRoot));}
        catch(...) {CertFreeCertificateContext(certificate);throw;}
        BYTE digest[32]{};DWORD digestSize=sizeof(digest);
        BOOL hashed=CryptHashCertificate2(BCRYPT_SHA256_ALGORITHM,0,nullptr,certificate->pbCertEncoded,certificate->cbCertEncoded,digest,&digestSize);
        CertFreeCertificateContext(certificate);winCheck(hashed,"Certificate SHA256");
        if(audit_)audit_->sample("signaling_chain_validated");
        bool pinned=false;
        for(const auto& pin:pins) {
            unsigned difference=0;
            for(size_t i=0;i<32;++i)difference|=digest[i]^static_cast<unsigned>(std::stoul(pin.substr(i*2,2),nullptr,16));
            if(!difference){pinned=true;break;}
        }
        if(!pinned)throw std::runtime_error("Signaling certificate pin mismatch; credentials not sent");
        DWORD status=0;size=sizeof(status);winCheck(WinHttpQueryHeaders(request_,WINHTTP_QUERY_STATUS_CODE|WINHTTP_QUERY_FLAG_NUMBER,nullptr,&status,&size,nullptr),"Upgrade status");
        if(status!=101)throw std::runtime_error("Signaling upgrade rejected");
        socket_=WinHttpWebSocketCompleteUpgrade(request_,0);winCheck(socket_!=nullptr,"Complete pinned WSS upgrade");++httpOpened;
        socketIo_=std::make_shared<AsyncHttpState>();socketIo_->websocket=true;attachAsyncHttp(socket_,socketIo_);close(request_);
        DWORD closeTimeout=500;
        winCheck(WinHttpSetOption(socket_,WINHTTP_OPTION_WEB_SOCKET_CLOSE_TIMEOUT,&closeTimeout,sizeof(closeTimeout)),"Bound WebSocket close handshake");
        if(audit_)audit_->sample("signaling_upgrade");
        open=true;
        reader_=std::thread([this,io=socketIo_] {
            nameThread(L"signaling-receive");
            try {
                std::string assembled;
                while(!stopping_) {
                    DWORD error=0;
                    {std::lock_guard lock(apiMutex_);if(stopping_ || !socket_)break;
                        io->beginRead();error=WinHttpWebSocketReceive(socket_,io->receive.data(),static_cast<DWORD>(io->receive.size()),nullptr,nullptr);}
                    if(!error)error=io->wait(AsyncHttpState::Operation::Read);
                    if(error){receiveError=error;break;}
                    DWORD read=0;WINHTTP_WEB_SOCKET_BUFFER_TYPE type;
                    {std::lock_guard lock(io->mutex);read=io->readBytes;type=io->readType;}
                    if(read>io->receive.size())throw std::runtime_error("Signaling read size invalid");
                    if(type==WINHTTP_WEB_SOCKET_CLOSE_BUFFER_TYPE){
                        USHORT status=0;DWORD consumed=0;BYTE reason[123]{};
                        std::lock_guard lock(apiMutex_);const auto query=socket_?WinHttpWebSocketQueryCloseStatus(socket_,&status,reason,sizeof(reason),&consumed):ERROR_WINHTTP_OPERATION_CANCELLED;
                        SecureZeroMemory(reason,sizeof(reason)); // Never forward untrusted reason text.
                        if(query==NO_ERROR)remoteCloseStatus=status;
                        break;
                    }
                    if(type!=WINHTTP_WEB_SOCKET_UTF8_MESSAGE_BUFFER_TYPE && type!=WINHTTP_WEB_SOCKET_UTF8_FRAGMENT_BUFFER_TYPE)throw std::runtime_error("Unexpected binary signaling");
                    if(assembled.size()+read>65536)throw std::runtime_error("Signaling size limit");
                    assembled.append(reinterpret_cast<char*>(io->receive.data()),read);
                    if(type==WINHTTP_WEB_SOCKET_UTF8_MESSAGE_BUFFER_TYPE) {
                        auto message=Json::parse(assembled);assembled.clear();
                        if(message.is_object() && message.value("type",std::string{})=="heartbeat"){lastHeartbeatUs=microseconds();continue;}
                        if(!messages.push(std::move(message)))throw std::runtime_error("Signaling queue full");
                    }
                }
            } catch(const std::exception& error){std::cerr<<"Signaling receive failed: "<<error.what()<<'\n';}
            open=false;
        });
        if(proof){
            Json request=*proof;
            request["type"]="lease-proof";
            request["deviceId"]=config.at("deviceId");
            request["token"]=config.at("token");
            send(request);
            return;
        }
        Json registration={{"type","register"},{"deviceId",config.at("deviceId")},{"token",config.at("token")},{"chatProtocol",1},{"sessionLeaseProtocol",1},{"streamRenewal",true}};
        if(config.value("controlHandoffProtocol",0)==1)registration["controlHandoffProtocol"]=1;
        if(config.value("viewerRoomProtocol",0)==2)registration["viewerRoomProtocol"]=2;
        if(config.value("roleInviteProtocol",0)==2){registration["roleInviteProtocol"]=1;registration["roleReverseProtocol"]=1;}
        if(config.value("concurrentInputProtocol",0)==1)registration["concurrentInputProtocol"]=1;
        if(config.at("role")=="host" && config.value("passwordAccessProtocol",0)==1){registration["passwordAccessProtocol"]=1;registration["passwordAccessEnabled"]=config.value("passwordAccessEnabled",false);}
        if(config.contains("hostPoolProtocol")){registration["hostPoolProtocol"]=config.at("hostPoolProtocol");registration["hostSlot"]=config.at("hostSlot");}
#ifdef NOVA_TURN_TLS_PILOT
        if(relayPilot(config)!=RelayPilot::Off)registration["turnTlsProtocol"]=1;
#endif
        send(registration);
    } catch(...) {interrupt();if(reader_.joinable())reader_.join();close(connection_);close(session_);throw;}
}
Signaling::~Signaling(){
    stopping_=true;open=false;const auto began=microseconds();
    interrupt();
    const auto shutdown=microseconds();if(reader_.joinable())reader_.join();
    const auto joined=microseconds();
    const auto websocketClosed=microseconds();
    {std::lock_guard writer(sendMutex_);close(connection_);close(session_);}
    const auto completed=microseconds();
    // Cleanup timing excludes asynchronous callback drainage. Never let diagnostics
    // throw out of teardown or include remote identities/credentials/reasons.
    try{Json event={{"type","signaling-cleanup"},{"nativeQpcUs",completed},{"role",host_?"host":"viewer"},{"interruptMs",interruptUs_.load()/1000.0},
        {"shutdownMs",(shutdown-began)/1000.0},{"readerJoinMs",(joined-shutdown)/1000.0},
        {"websocketCloseMs",(websocketClosed-joined)/1000.0},{"handlesCloseMs",(completed-websocketClosed)/1000.0},{"totalMs",(completed-began)/1000.0}};
        if(host_ && hostSlot_>=0 && hostSlot_<4)event["hostSlot"]=hostSlot_;publishDesktop(std::move(event));
    }catch(...){}
}
void Signaling::interrupt(){
    const auto began=microseconds();open=false;stopping_=true;
    {std::lock_guard lock(apiMutex_);
        if(socketIo_)socketIo_->cancel();if(requestIo_)requestIo_->cancel();
        // APIs have returned; pending ASYNC operations may now be cancelled by
        // closing their owned handle. Callback contexts retain all IO buffers.
        close(socket_);close(request_);
    }
    const auto elapsed=microseconds()-began;auto previous=interruptUs_.load();
    while(previous<elapsed && !interruptUs_.compare_exchange_weak(previous,elapsed)){}
}
void Signaling::send(const Json& message){
    auto text=message.dump();if(text.size()>65536)throw std::runtime_error("Signaling size limit");std::lock_guard writer(sendMutex_);auto io=socketIo_;DWORD error=0;
    {std::lock_guard lock(apiMutex_);if(!open || stopping_ || !socket_ || !io)throw std::runtime_error("Signaling closed");
        io->beginWrite(std::move(text));error=WinHttpWebSocketSend(socket_,WINHTTP_WEB_SOCKET_UTF8_MESSAGE_BUFFER_TYPE,io->send.data(),static_cast<DWORD>(io->send.size()));}
    if(!error)error=io->wait(AsyncHttpState::Operation::Write,5000);
    if(error){interrupt();throw Error(HRESULT_FROM_WIN32(error),"Signaling send");}
}
}
