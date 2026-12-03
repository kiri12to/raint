"use strict";

const frameLimit=120;
const framePrefix=index=>`frames/${String(index).padStart(3,"0")}/`;
const frameOf=project=>({id:uuid(),exposure:1,project});

async function readArtwork(blob) {
    const entries=await unzipProject(blob),header=entries.get("animation.json");
    if(!header)return {project:await readPaintingEntries(entries),animation:null};
    if(header.size>128000)throw new Error("The animation metadata is too large.");
    const meta=JSON.parse(decoder.decode(await header.read()));
    if(meta.Version!==1||!Array.isArray(meta.Frames)||meta.Frames.length<1||meta.Frames.length>frameLimit||
        !Number.isInteger(meta.Fps)||meta.Fps<1||meta.Fps>60||!Number.isInteger(meta.Active)||meta.Active<0||meta.Active>=meta.Frames.length)
        throw new Error("Unsupported Raint animation.");
    const partitions=meta.Frames.map(()=>new Map());
    for(const [path,entry] of entries) {
        if(path==="animation.json")continue;
        const match=/^frames\/(\d{3})\/(.+)$/.exec(path);
        if(!match||!partitions[+match[1]])throw new Error("Invalid frame archive entry.");
        partitions[+match[1]].set(match[2],entry);
    }
    const title=typeof meta.Title==="string"&&meta.Title.trim()?meta.Title:"Untitled animation";
    const frames=[],ids=new Set();
    for(let i=0;i<meta.Frames.length;i++) {
        const frame=meta.Frames[i];
        if(!frame||!idPattern.test(frame.Id)||ids.has(frame.Id)||!Number.isInteger(frame.Exposure)||frame.Exposure<1||frame.Exposure>120)
            throw new Error("Invalid frame metadata.");
        ids.add(frame.Id);
        const project=await readPaintingEntries(partitions[i]);
        if(i&&(project.width!==frames[0].project.width||project.height!==frames[0].project.height))throw new Error("Animation frames must have matching dimensions.");
        project.title=title;
        frames.push({id:frame.Id,exposure:frame.Exposure,project});
    }
    return {project:frames[meta.Active].project,animation:{title,fps:meta.Fps,loop:meta.Loop!==false,index:meta.Active,frames}};
}

function writeAnimation(animation) {
    const {title,fps,loop,index,frames}=animation;
    const files=[["animation.json",encoder.encode(JSON.stringify({Version:1,Title:title,Fps:fps,Loop:loop,Active:index,
        Frames:frames.map(({id,exposure})=>({Id:id,Exposure:exposure}))}))]];
    frames.forEach(({project},i)=>{
        for(const [path,data] of paintingEntries({...project,title:""}))files.push([framePrefix(i)+path,data]);
    });
    return zipProject(files);
}

function pngChunk(type,data) {
    const bytes=new Uint8Array(12+data.length),view=new DataView(bytes.buffer);
    view.setUint32(0,data.length);bytes.set(encoder.encode(type),4);bytes.set(data,8);
    view.setUint32(8+data.length,crc(bytes.subarray(4,8+data.length)));
    return bytes;
}

async function animatedPng(animation) {
    const result=[new Uint8Array([137,80,78,71,13,10,26,10])];
    let sequence=0,bytes=8,format;
    const append=(type,data)=>{
        const chunk=pngChunk(type,data);bytes+=chunk.length;
        if(bytes>MAX)throw new Error("The exported animation exceeds 80 MB.");
        result.push(chunk);
    };
    for(let i=0;i<animation.frames.length;i++) {
        const {project,exposure}=animation.frames[i],image=drawScaled(project,2048);
        const blob=await new Promise((resolve,reject)=>image.toBlob(b=>b?resolve(b):reject(new Error("Could not render this frame.")),"image/png"));
        const frame=new Uint8Array(await blob.arrayBuffer()),view=new DataView(frame.buffer);
        const ihdr=frame.slice(16,29);
        if(!format) {
            format=ihdr;append("IHDR",ihdr);
            const ac=new Uint8Array(8),header=new DataView(ac.buffer);
            header.setUint32(0,animation.frames.length);header.setUint32(4,animation.loop?0:1);
            append("acTL",ac);
        } else if(ihdr.some((byte,j)=>byte!==format[j]))throw new Error("Animation frame formats do not match.");
        const fc=new Uint8Array(26),control=new DataView(fc.buffer);
        control.setUint32(0,sequence++);control.setUint32(4,image.width);control.setUint32(8,image.height);
        control.setUint16(20,exposure);control.setUint16(22,animation.fps);
        append("fcTL",fc);
        for(let at=8;at+12<=frame.length;) {
            const length=view.getUint32(at),type=decoder.decode(frame.subarray(at+4,at+8));
            if(at+12+length>frame.length)throw new Error("Invalid PNG frame.");
            if(type==="IDAT") {
                const data=frame.subarray(at+8,at+8+length);
                if(!i)append("IDAT",data);
                else {
                    const block=new Uint8Array(4+length);new DataView(block.buffer).setUint32(0,sequence++);
                    block.set(data,4);append("fdAT",block);
                }
            }
            at+=12+length;
        }
    }
    append("IEND",new Uint8Array(0));
    return new Blob(result,{type:"image/png"});
}
