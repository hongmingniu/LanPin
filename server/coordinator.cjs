'use strict';
// LanPin's room coordinator and opaque relay. Uses only Node.js standard modules.
const http=require('node:http'),crypto=require('node:crypto'),dgram=require('node:dgram'),net=require('node:net');
const accessHash=process.env.LANPIN_ACCESS_SHA256||'';
if(!/^[0-9a-f]{64}$/i.test(accessHash))throw new Error('LANPIN_ACCESS_SHA256 must contain a SHA-256 digest');
const publicIp=process.env.LANPIN_PUBLIC_IPV4||'127.0.0.1';
if(net.isIP(publicIp)!==4)throw new Error('An explicit IPv4 address is required');
function setting(name,fallback,min,max){const value=Number(process.env[name]??fallback);if(!Number.isSafeInteger(value)||value<min||value>max)throw new Error('Invalid configuration: '+name);return value;}
const rooms=new Map(),connections=new Set();
const waitMs=setting('LANPIN_PUNCH_MS',5000,300,10000);
const quota=setting('LANPIN_MAX_ROOM_BYTES',268435456,65536,1099511627776);
const httpPort=setting('LANPIN_HTTP_PORT',39182,0,65535);
let udpPort=setting('LANPIN_UDP_PORT',38433,0,65535);
function same(a,b){return a.length===b.length&&crypto.timingSafeEqual(a,b);}
function packet(op,body){
  const bytes=Buffer.isBuffer(body)?body:Buffer.from(body);let head;
  if(bytes.length<126){head=Buffer.from([0x80|op,bytes.length]);}
  else if(bytes.length<=65535){head=Buffer.alloc(4);head[0]=0x80|op;head[1]=126;head.writeUInt16BE(bytes.length,2);}
  else{head=Buffer.alloc(10);head[0]=0x80|op;head[1]=127;head.writeBigUInt64BE(BigInt(bytes.length),2);}
  return Buffer.concat([head,bytes]);
}
function finish(room,message){
  if(!room||room.closed)return;room.closed=true;clearTimeout(room.timer);clearTimeout(room.expiry);rooms.delete(room.id);
  for(const ws of room.peers){if(ws){ws.room=null;if(message)ws.json({type:'error',message});ws.close();}}
  room.token.fill(0);
}
class Client{
  constructor(socket){this.socket=socket;this.buf=Buffer.alloc(0);this.fragments=[];this.fragmentBytes=0;this.fragmentOp=0;this.room=null;this.role=-1;this.closed=false;this.alive=Date.now();this.messages=0;
    socket.on('data',data=>{try{this.read(data);}catch{this.close(1002);}});
    socket.on('error',()=>this.cleanup());socket.on('close',()=>this.cleanup());
    this.initTimer=setTimeout(()=>{if(!this.room)this.close(1008);},10000);connections.add(this);
  }
  send(op,body){if(this.closed||this.socket.destroyed)return false;return this.socket.write(packet(op,body));}
  json(value){this.send(1,JSON.stringify(value));}
  close(code=1000){if(this.closed)return;this.send(8,Buffer.from([code>>8,code&255]));this.closed=true;this.socket.end();setTimeout(()=>this.socket.destroy(),500).unref();this.cleanup();}
  cleanup(){clearTimeout(this.initTimer);connections.delete(this);if(this.room)finish(this.room,'另一端已断开，请重新分享或连接。');}
  read(data){
    this.buf=Buffer.concat([this.buf,data]);if(this.buf.length>131072)throw new Error('frame buffer limit');
    while(this.buf.length>=2){
      let b=this.buf,op=b[0]&15,fin=!!(b[0]&128),n=b[1]&127,at=2;
      if((b[0]&112)||!(b[1]&128)||![0,1,2,8,9,10].includes(op))throw new Error('invalid websocket frame');
      if(n===126){if(b.length<4)return;n=b.readUInt16BE(2);at=4;if(n<126)throw new Error('noncanonical length');}
      else if(n===127){if(b.length<10)return;let big=b.readBigUInt64BE(2);if(big>65536n||big<65536n)throw new Error('frame length');n=Number(big);at=10;}
      if(n>65536||(op>=8&&(!fin||n>125)))throw new Error('frame limit');
      if(b.length<at+4+n)return;let mask=b.subarray(at,at+4);at+=4;let body=Buffer.from(b.subarray(at,at+n));
      for(let i=0;i<n;i++)body[i]^=mask[i%4];this.buf=b.subarray(at+n);
      if(op===8){this.close();return;}if(op===9){this.send(10,body);continue;}if(op===10){this.alive=Date.now();continue;}
      if(op===0){if(!this.fragmentOp)throw new Error('unexpected continuation');this.fragments.push(body);this.fragmentBytes+=body.length;}
      else{if(this.fragmentOp)throw new Error('overlapping message');this.fragmentOp=op;this.fragments=[body];this.fragmentBytes=body.length;}
      if(this.fragmentBytes>65536)throw new Error('message limit');
      if(fin){let message=Buffer.concat(this.fragments,this.fragmentBytes),kind=this.fragmentOp;this.fragments=[];this.fragmentOp=0;this.fragmentBytes=0;this.message(kind,message);}
    }
  }
  message(op,body){
    if(op===2){
      const room=this.room;if(!room||room.path!=='relay')throw new Error('binary before relay selection');
      room.bytes+=body.length;if(room.bytes>quota){finish(room,'本次中继流量已达到服务器设置的会话限额。');return;}
      const peer=room.peers[1-this.role];if(!peer)throw new Error('peer missing');
      if(peer.socket.writableLength>1048576){finish(room,'中继接收端持续拥塞，请重连。');return;}
      if(!peer.send(2,body)){this.socket.pause();peer.socket.once('drain',()=>{if(!this.closed)this.socket.resume();});}
      return;
    }
    if(body.length>4096||++this.messages>128)throw new Error('control message limit');
    let m=JSON.parse(body.toString('utf8'));
    if(!this.room){
      if(m.type==='create'){
        if(typeof m.access!=='string'||m.access.length>256||!same(crypto.createHash('sha256').update(m.access).digest(),Buffer.from(accessHash,'hex'))){this.json({type:'error',message:'协调服务器访问码不正确。'});this.close(1008);return;}
        if(rooms.size>=16){this.json({type:'error',message:'协调服务器房间已满。'});this.close(1013);return;}
        const id=crypto.randomBytes(16).toString('hex'),token=crypto.randomBytes(32);
        const room={id,token,peers:[this,null],observed:[null,null],punched:[false,false],relay:!!m.forceRelay,path:null,bytes:0,closed:false};
        rooms.set(id,room);this.room=room;this.role=0;clearTimeout(this.initTimer);
        room.expiry=setTimeout(()=>finish(room,'分享信息已过期，请重新生成。'),600000);
        this.json({type:'created',room:id,token:token.toString('base64url')});
      }else if(m.type==='join'){
        if(typeof m.room!=='string'||!/^[0-9a-f]{32}$/.test(m.room)||typeof m.token!=='string'||m.token.length>64)throw new Error('join bounds');
        const room=rooms.get(m.room),token=Buffer.from(m.token,'base64url');
        if(!room||room.closed||!same(room.token,token)||room.peers[1]){this.json({type:'error',message:'房间不存在、已过期或已有人接入。'});this.close(1008);return;}
        room.peers[1]=this;this.room=room;this.role=1;room.relay=room.relay||!!m.forceRelay;clearTimeout(this.initTimer);clearTimeout(room.expiry);
        room.expiry=setTimeout(()=>finish(room,'本次房间达到 1 小时限制，请重新分享。'),3600000);
        for(const peer of room.peers)peer.json({type:'peer',udpHost:publicIp,udpPort});
        room.timer=setTimeout(()=>selectPath(room,'relay'),waitMs);
        if(room.relay)selectPath(room,'relay');
      }else throw new Error('unknown first message');
    }else if(m.type==='punch'){
      const room=this.room;room.punched[this.role]=true;if(room.punched.every(Boolean)&&!room.relay)selectPath(room,'p2p');
    }else if(m.type==='fallback')selectPath(this.room,'relay');
    else throw new Error('unknown control');
  }
}
function selectPath(room,path){if(room.closed||room.path||!room.peers.every(Boolean))return;room.path=path;clearTimeout(room.timer);if(process.env.LANPIN_DIAGNOSTIC==='1')console.log(JSON.stringify({event:'path',path,mapped:room.observed.map(Boolean),punched:room.punched}));for(const peer of room.peers)peer.json({type:'selected',path});}
const udp=dgram.createSocket('udp4');
udp.on('message',(msg,source)=>{
  if(process.env.LANPIN_DISABLE_UDP==='1'||msg.length!==45||msg.subarray(0,4).toString()!=='LPR2'||msg[20]>1)return;
  const room=rooms.get(msg.subarray(4,20).toString('hex')),role=msg[20];
  if(!room||room.closed||room.path||!room.peers[role])return;
  if(!same(crypto.createHmac('sha256',room.token).update(msg.subarray(0,29)).digest().subarray(0,16),msg.subarray(29)))return;
  const previous=room.observed[role];if(previous&&Date.now()-previous.when<500)return;
  room.observed[role]={host:source.address,port:source.port,when:Date.now()};
  if(process.env.LANPIN_DIAGNOSTIC==='1')console.log(JSON.stringify({event:'mapping',role,host:source.address,port:source.port}));
  if(room.observed.every(Boolean))for(let i=0;i<2;i++)room.peers[i].json({type:'candidate',host:room.observed[1-i].host,port:room.observed[1-i].port});
});
udp.on('error',error=>{console.error('UDP listener failed:',error.code);process.exitCode=1;server.close();});
const server=http.createServer((req,res)=>{if(req.url==='/health'){res.writeHead(200,{'Content-Type':'application/json'});res.end(JSON.stringify({ok:true,version:'0.6.0'}));}else{res.writeHead(404);res.end();}});
server.on('upgrade',(req,socket,head)=>{
  const key=req.headers['sec-websocket-key'];
  if(req.url!=='/connect'||connections.size>=64||req.headers['sec-websocket-version']!=='13'||typeof key!=='string'||!/^[-A-Za-z0-9+/]{22}==$/.test(key)||Buffer.from(key,'base64').length!==16||req.headers['sec-websocket-extensions']){socket.destroy();return;}
  const accept=crypto.createHash('sha1').update(key+'258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
  socket.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: '+accept+'\r\n\r\n');
  const client=new Client(socket);if(head.length){try{client.read(head);}catch{client.close(1002);}}
});
const heartbeat=setInterval(()=>{for(const ws of connections){if(Date.now()-ws.alive>45000)ws.close();else ws.send(9,Buffer.alloc(0));}},15000);heartbeat.unref();
udp.bind(udpPort,'0.0.0.0',()=>{udpPort=udp.address().port;server.listen(httpPort,'127.0.0.1',()=>console.log(JSON.stringify({event:'ready',httpPort:server.address().port,udpPort,version:'0.6.0'})));});
function shutdown(){for(const room of [...rooms.values()])finish(room,'协调服务已停止。');for(const ws of connections)ws.close();server.close();udp.close();clearInterval(heartbeat);}
process.on('SIGTERM',shutdown);process.on('SIGINT',shutdown);
