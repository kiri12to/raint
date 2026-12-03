"use strict";
const EDGE = 128, BYTES = EDGE * EDGE * 4, MAX = 80 * 1024 * 1024, MAX_RAW = 256 * 1024 * 1024;
const uuid = () => crypto.randomUUID();
const encoder = new TextEncoder(), decoder = new TextDecoder("utf-8", {fatal:true});
const encodedTiles = new WeakMap();
const modes = ["Normal","Multiply","Screen","Overlay","Darken","Lighten","Add","Difference","SoftLight","HardLight","ColorDodge","ColorBurn","Subtract","Exclusion","Hue","Saturation","Color","Luminosity"];
const crcTable = Uint32Array.from({length:256},(_,v)=>{
    for (let i=0;i<8;i++) v=(v>>>1)^((v&1)?0xedb88320:0);
    return v;
});
function crc(bytes) {
    let v=-1;
    for(const b of bytes) v=(v>>>8)^crcTable[(v^b)&255];
    return (v^-1)>>>0;
}
async function transform(blob, codec, cap) {
    const reader=blob.stream().pipeThrough(codec).getReader();
    const parts=[];
    let size=0;
    try {
        for (;;) {
            const {done,value}=await reader.read();
            if (done) break;
            size+=value.length;
            if (size>cap) throw new Error("A painting archive entry is too large.");
            parts.push(value);
        }
    } finally {await reader.cancel();}
    return new Uint8Array(await new Blob(parts).arrayBuffer());
}
async function unzipProject(blob) {
    if (blob.size<22||blob.size>MAX) throw new Error("The project exceeds the 80 MB phone limit.");
    const bytes=new Uint8Array(await blob.arrayBuffer()), view=new DataView(bytes.buffer);
    const u16=o=>view.getUint16(o,true),u32=o=>view.getUint32(o,true);
    let footer=bytes.length-22;
    const floor=Math.max(0,footer-65535);
    while(footer>=floor&&(u32(footer)!==0x06054b50||footer+22+u16(footer+20)!==bytes.length)) footer--;
    if(footer<floor||u16(footer+4)||u16(footer+6)) throw new Error("This is not a Raint painting.");
    const n=u16(footer+10), central=u32(footer+16), results=new Map();
    if(n<1||n>4096||central+u32(footer+12)!==footer) throw new Error("Invalid painting directory.");
    let size=0, p=central;
    for(let i=0;i<n;i++) {
        if(p+46>footer||u32(p)!==0x02014b50) throw new Error("Invalid painting directory entry.");
        const method=u16(p+10), hash=u32(p+16), packed=u32(p+20), raw=u32(p+24), name=u16(p+28), at=u32(p+42);
        const end=p+46+name+u16(p+30)+u16(p+32);
        if(end>footer||at+30>central||u32(at)!==0x04034b50||(u16(p+8)&1)||![0,8].includes(method)) throw new Error("Invalid painting entry.");
        const key=decoder.decode(bytes.subarray(p+46,p+46+name)), start=at+30+u16(at+26)+u16(at+28);
        size+=raw;
        if(size>MAX_RAW||results.has(key)||start+packed>central) throw new Error("Painting has too much data or a damaged entry.");
        results.set(key,{size:raw,encoded:{method,checksum:hash,payload:blob.slice(start,start+packed),size:raw},async read(){
            const data=method===0?bytes.slice(start,start+packed):
                await transform(blob.slice(start,start+packed),new DecompressionStream("deflate-raw"),raw);
            if(data.length!==raw||crc(data)!==hash) throw new Error("Damaged painting data.");
            return data;
        }});
        p=end;
    }
    if(p!==footer) throw new Error("Invalid painting directory length.");
    return results;
}
async function encodeProjectEntry(data) {
    const compressed=await transform(new Blob([data]),new CompressionStream("deflate-raw"),data.length*2+300);
    const method=compressed.length<data.length?8:0;
    return {method,payload:method?compressed:data,checksum:crc(data),size:data.length};
}
function encodeTile(tile) {
    if(!encodedTiles.has(tile))encodedTiles.set(tile,encodeProjectEntry(tileBytes(tile)));
    return encodedTiles.get(tile);
}
async function zipProject(files) {
    let offset=0,rawSize=0;
    const parts=[],central=[];
    for(const [path,get] of files) {
        const item=typeof get==="function"?await get():await encodeProjectEntry(get),name=encoder.encode(path);
        const {method,payload,checksum,size}=item,packed=payload.size??payload.length;
        rawSize+=size;
        if(rawSize>MAX_RAW||central.length>=4096) throw new Error("Painting has too much raster data for the phone.");
        const l=new Uint8Array(30+name.length),c=new Uint8Array(46+name.length);
        const a=new DataView(l.buffer),b=new DataView(c.buffer);
        a.setUint32(0,0x04034b50,true); a.setUint16(4,20,true); a.setUint16(6,2048,true);
        a.setUint16(8,method,true); a.setUint16(12,33,true);
        a.setUint32(14,checksum,true); a.setUint32(18,packed,true); a.setUint32(22,size,true);
        a.setUint16(26,name.length,true); l.set(name,30);
        b.setUint32(0,0x02014b50,true); b.setUint16(4,20,true); b.setUint16(6,20,true); b.setUint16(8,2048,true);
        b.setUint16(10,method,true); b.setUint16(14,33,true); b.setUint32(16,checksum,true);
        b.setUint32(20,packed,true); b.setUint32(24,size,true); b.setUint16(28,name.length,true);
        b.setUint32(42,offset,true); c.set(name,46);
        parts.push(l,payload); central.push(c);
        offset+=l.length+packed;
        if(offset>MAX) throw new Error("Painting is over 80 MB.");
    }
    const tail=new ArrayBuffer(22),t=new DataView(tail);
    t.setUint32(0,0x06054b50,true);t.setUint16(8,central.length,true);t.setUint16(10,central.length,true);
    t.setUint32(12,central.reduce((s,b)=>s+b.length,0),true);t.setUint32(16,offset,true);
    const blob=new Blob([...parts,...central,tail],{type:"application/octet-stream"});
    if(blob.size>MAX) throw new Error("Painting is over 80 MB.");
    return blob;
}
const layer=newName=>({id:uuid(), name:newName, visible:true, locked:false, alphaLock:false, clip:false, opacity:255, blend:"Normal",
    mask:false, parentId:null, isGroup:false, text:null, paint:new Map(), masks:new Map()});
function newPainting(title,w,h,transparent) {
    const first=layer("Layer 1");
    return {format:"raint",version:1,title,width:w,height:h,paper:transparent?0:0xffffffff,dpi:96,active:first.id,layers:[first]};
}
const idPattern=/^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i;
const xyKey=(x,y)=>x+"_"+y;
async function readPainting(blob) {
    return readPaintingEntries(await unzipProject(blob));
}
async function readPaintingEntries(entries) {
    const manifest=entries.get("manifest.json");
    if(!manifest||manifest.size>2000000) throw new Error("The painting manifest is missing.");
    const p=JSON.parse(decoder.decode(await manifest.read()));
    if(p.format!=="raint"||p.version!==1||![p.width,p.height].every(v=>Number.isInteger(v)&&v>=1&&v<=8192)||
        !Array.isArray(p.layers)||p.layers.length<1||p.layers.length>512) throw new Error("Unsupported Raint painting.");
    p.title=typeof p.title==="string"&&p.title?p.title:"Untitled";
    const byID=new Map(), byPath=new Map();
    for(const l of p.layers) {
        if(!idPattern.test(l.id)||byID.has(l.id)||!modes.includes(l.blend)||
            !Number.isInteger(l.opacity)||l.opacity<0||l.opacity>255) throw new Error("Invalid layer metadata.");
        l.paint=new Map(); l.masks=new Map();
        byID.set(l.id,l); byPath.set(l.id.replaceAll("-","").toLowerCase(),l);
    }
    const ordered=[];
    function visit(parent,depth) {
        if(depth>10) throw new Error("Invalid nested groups.");
        for(const l of p.layers) {
            if((l.parentId??null)!==parent) continue;
            if(l.isGroup) visit(l.id,depth+1);
            ordered.push(l.id);
        }
    }
    visit(null,0);
    if(ordered.length!==p.layers.length||ordered.some((id,i)=>id!==p.layers[i].id)) throw new Error("Invalid layer grouping.");
    if(!byID.has(p.active)) p.active=p.layers.at(-1).id;
    const tasks=[];
    for(const [name,item] of entries) {
        if(name==="manifest.json") continue;
        const match=/^layers\/([a-f0-9]{32})\/(paint|mask)\/(\d+)_(\d+)\.bin$/i.exec(name);
        if(!match) throw new Error("Unsupported project archive entry.");
        const l=byPath.get(match[1].toLowerCase()), x=+match[3],y=+match[4],key=xyKey(x,y), mask=match[2]==="mask";
        const map=mask?l?.masks:l?.paint;
        if(!map||l.isGroup||x*EDGE>=p.width||y*EDGE>=p.height||item.size!==BYTES||map.has(key)||(mask&&!l.mask))
            throw new Error("Invalid project tile.");
        const tile={raw:null}; map.set(key,tile);
        tasks.push(async()=>{tile.raw=await item.read();encodedTiles.set(tile,item.encoded);});
    }
    for(let n=0;n<tasks.length;n+=12) await Promise.all(tasks.slice(n,n+12).map(f=>f()));
    return p;
}
function snapshot(p) {return {...p,layers:p.layers.map(l=>({...l,paint:new Map(l.paint),masks:new Map(l.masks)}))};}
function writePainting(p) {
    return zipProject(paintingEntries(p));
}
function paintingEntries(p) {
    const meta={...p,layers:p.layers.map(({paint,masks,...layerMeta})=>layerMeta)};
    const files=[["manifest.json",encoder.encode(JSON.stringify(meta))]];
    for(const l of p.layers) {
        const path="layers/"+l.id.replaceAll("-","")+"/";
        for(const [key,t] of l.paint) files.push([path+"paint/"+key+".bin",()=>encodeTile(t)]);
        for(const [key,t] of l.masks) files.push([path+"mask/"+key+".bin",()=>encodeTile(t)]);
    }
    return files;
}
const raster=(w=EDGE,h=EDGE)=>Object.assign(document.createElement("canvas"),{width:w,height:h});
function tileImage(tile) {
    if(tile.image) return tile.image;
    const image=raster(),p=new ImageData(EDGE,EDGE),b=tile.raw;
    for(let i=0;i<BYTES;i+=4) {
        if(!b[i+3]) continue;
        const k=255/b[i+3];
        p.data[i]=b[i+2]*k; p.data[i+1]=b[i+1]*k; p.data[i+2]=b[i]*k; p.data[i+3]=b[i+3];
    }
    image.getContext("2d").putImageData(p,0,0);
    tile.image=image;
    return image;
}
function tileBytes(tile) {
    if(tile.raw) return tile.raw;
    const p=tile.image.getContext("2d").getImageData(0,0,EDGE,EDGE).data,b=new Uint8Array(BYTES);
    for(let i=0;i<BYTES;i+=4) {
        const k=p[i+3]/255;
        b[i]=Math.round(p[i+2]*k); b[i+1]=Math.round(p[i+1]*k); b[i+2]=Math.round(p[i]*k); b[i+3]=p[i+3];
    }
    return b;
}
