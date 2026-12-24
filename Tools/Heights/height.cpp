// Private Z1 terrain support. Compiles to WebAssembly with no host I/O.
// Read only the signed ground heights in a single ordinary compressed CNK0
// stream from the installed game. No geometry, textures or asset files leave
// the worker. Format references and tool versions are in Research/GAMEPLAY.md.
#include <stdint.h>
#include <string.h>
#include "lzham_decomp.h"

namespace {
constexpr uint32_t input_max = 4u<<20;
constexpr uint32_t output_max = 8u<<20;
constexpr uint32_t sample_count = 16*65*65;
alignas(16) uint8_t input[input_max];
alignas(16) uint8_t scratch[output_max];
int16_t values[sample_count];

struct Cursor {
  const uint8_t* p;
  uint32_t left;
  bool skip(uint32_t n) {
    if(n>left)return false;
    left-=n;
    p+=n;
    return true;
  }
  uint32_t word(){
    if(left<4)return ~uint32_t(0);
    uint32_t v;
    memcpy(&v,p,sizeof v);
    skip(4);
    return v;
  }
  bool region(){
    const auto size=word();
    return skip(size);
  }
};

// The build stores 4x4 tiles ordered by world Z, then world X. Within each
// 65x65 sample grid the value at index 65*x+z is measured in 1/32 metres.
bool heights(Cursor r,int x,int z){
  if(r.word()!=16)return false;
  for(int t=0;t<16;t++){
    if(r.word()!=uint32_t(z+t/4)||r.word()!=uint32_t(x+t%4)||!r.skip(8))return false;
    auto ecosystems=r.word();
    if(ecosystems>4096)return false;
    for(uint32_t e=0;e<ecosystems;e++){
      if(!r.skip(4))return false;
      auto flora=r.word();
      if(flora>4096)return false;
      for(uint32_t f=0;f<flora;f++){
        auto n=r.word();
        if(n>r.left/8||!r.skip(n*8))return false;
      }
    }
    if(!r.skip(12)||!r.region()||!r.region())return false;
  }
  if(!r.skip(4)||r.word()!=sample_count||r.left<sample_count*4)return false;
  for(uint32_t i=0;i<sample_count;i++)memcpy(&values[i],r.p+4*i,2);
  return true;
}
}
extern "C" uint8_t* source(){return input;}
extern "C" int16_t* ground(uint32_t size,int x,int z){
  if(size<20||size>input_max||x< -64||x>60||z< -64||z>60||x%4||z%4)return nullptr;
  Cursor r{input,size};
  if(r.word()!=0x304b4e43u||r.word()!=2)return nullptr;
  const auto length=r.word(), compressed=r.word();
  if(length>output_max||length<sample_count*4||compressed!=r.left)return nullptr;
  lzham_z_stream stream={};
  if(lzham::lzham_lib_z_inflateInit2(&stream,20)!=LZHAM_Z_OK)return nullptr;
  stream.next_in=r.p;
  stream.avail_in=compressed;
  stream.next_out=scratch;
  stream.avail_out=length;
  const int result=lzham::lzham_lib_z_inflate(&stream,LZHAM_Z_FINISH);
  lzham::lzham_lib_z_inflateEnd(&stream);
  if(result!=LZHAM_Z_STREAM_END||stream.avail_out||stream.avail_in>4)return nullptr;
  return heights({scratch,length},x,z)?values:nullptr;
}
