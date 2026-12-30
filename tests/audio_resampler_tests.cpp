#include "../native/network/audio_resampler.h"
#include "../native/pcm_join.h"
#include <iostream>
#include <limits>
#include <stdexcept>

using nova::net::AudioResampler;
static void require(bool ok){if(!ok)throw std::runtime_error("PCM regression");}

// Compare the former variable-size averaging with the production converter.
static void tone(unsigned hz,unsigned frequency,bool stop){
    AudioResampler filter(hz);
    double sum=0,oldPower=0,newPower=0;
    unsigned count=0,phase=0,outputs=0;
    for(unsigned i=0;i<hz;++i){
        const double v=16000*std::sin(6.283185307179586*frequency*i/hz);
        int16_t sample=0;
        sum+=v;++count;phase+=AudioResampler::rate;
        const bool ready=filter.push(v,sample);
        require(ready==(phase>=hz));
        if(!ready)continue;
        phase-=hz;
        if(++outputs>240){
            oldPower+=(sum/count)*(sum/count);
            newPower+=double(sample)*sample;
        }
        sum=0;count=0;
    }
    require(outputs==24000);
    const double oldRms=std::sqrt(oldPower/23760),rms=std::sqrt(newPower/23760);
    std::cout<<hz<<" Hz, tone "<<frequency<<" Hz, RMS "<<oldRms<<" -> "<<rms<<std::endl;
    if(stop)require(rms<25 && rms<oldRms/100);
    else require(rms>11100 && rms<11500);
    filter.reset();
    for(unsigned i=0;i<hz/100;++i){
        int16_t out=1;
        if(filter.push(0,out))require(out==0);
    }
}

template<unsigned Rate,unsigned Size> void checkJoin(){
    nova::PcmJoin<Rate> join;
    std::array<int16_t,Size> data;
    data.fill(30000);
    join.template prepare<Size>(data.data(),true);
    require(data.front()==0 && data[Rate/500-1]==30000);
    data.fill(-30000);
    join.dropped=true;
    join.template prepare<Size>(data.data(),false);
    require(data.front()==30000 && data[Rate/500-1]==-30000);
    for(unsigned i=1;i<Size;++i)require(std::abs(data[i]-data[i-1])<2000);
    auto copy=data;
    join.template prepare<Size>(data.data(),false);
    require(data==copy);
}
int main(){
    checkJoin<16000,320>();
    checkJoin<24000,240>();
    for(unsigned hz:{24000u,32000u,44100u,48000u,88200u,96000u,192000u,384000u}){
        tone(hz,1000,false);
        tone(hz,8000,false);
        if(hz>24000)tone(hz,15000,true);
    }
    AudioResampler pcm(24000);
    int16_t out=0;
    require(pcm.push(50000,out)&&out==32767);
    require(pcm.push(-50000,out)&&out==-32768);
    require(pcm.push(std::numeric_limits<double>::quiet_NaN(),out)&&out==0);
}
