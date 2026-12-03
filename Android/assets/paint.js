"use strict";
const activeLayer=p=>p.layers.find(l=>l.id===p.active);
const eraserTip = {...brushes[0], id:"eraser", hardness:.85};
const blendCSS={"Add":"lighter","SoftLight":"soft-light","HardLight":"hard-light","ColorDodge":"color-dodge","ColorBurn":"color-burn"};
const paperColor=n=>"rgba("+[(n>>>16)&255,(n>>>8)&255,n&255,(n>>>24)/255].join(",")+")";
function subtract(dst,source) {
    const buf=dst.getImageData(0,0,EDGE,EDGE),s=source.getContext("2d").getImageData(0,0,EDGE,EDGE).data,d=buf.data;
    for(let i=0;i<BYTES;i+=4) {
        const a=s[i+3]/255,b=d[i+3]/255,alpha=a+b*(1-a);
        if(!a) continue;
        for(let n=0;n<3;n++) {
            const x=s[i+n],y=d[i+n];
            d[i+n]=(a*(1-b)*x+b*(1-a)*y+a*b*Math.max(0,y-x))/alpha;
        }
        d[i+3]=alpha*255;
    }
    dst.putImageData(buf,0,0);
}
function composite(project,key) {
    function stack(parent) {
        let result=null, base=null;
        for(const layer of project.layers) {
            if((layer.parentId??null)!==parent) continue;
            if(!layer.clip) base=null;
            if(!layer.visible||layer.opacity===0||(layer.clip&&!base)) continue;
            const t=layer.paint.get(key);
            let image=layer.isGroup?stack(layer.id):t?tileImage(t):null;
            if(!image) continue;
            const mask=layer.masks.get(key);
            if(layer.opacity!==255||mask||layer.clip) {
                const copy=raster(),ctx=copy.getContext("2d");
                ctx.globalAlpha=layer.opacity/255;ctx.drawImage(image,0,0);
                ctx.globalAlpha=1;ctx.globalCompositeOperation="destination-in";
                if(mask) {
                    if(!mask.alpha) {
                        const m=tileBytes(mask),a=new ImageData(EDGE,EDGE);
                        for(let i=0;i<BYTES;i+=4) a.data[i+3]=m[i+2];
                        mask.alpha=raster();mask.alpha.getContext("2d").putImageData(a,0,0);
                    }
                    ctx.drawImage(mask.alpha,0,0);
                }
                if(layer.clip) ctx.drawImage(base,0,0);
                image=copy;
            }
            if(!layer.clip) base=image;
            if(!result) {
                result=raster();
                if(parent===null&&project.paper) {
                    const ctx=result.getContext("2d");
                    ctx.fillStyle=paperColor(project.paper);ctx.fillRect(0,0,EDGE,EDGE);
                }
            }
            const ctx=result.getContext("2d");
            if(layer.blend==="Subtract") subtract(ctx,image);
            else {
                ctx.globalCompositeOperation=layer.blend==="Normal"?"source-over":blendCSS[layer.blend]??layer.blend.toLowerCase();
                ctx.drawImage(image,0,0);
            }
        }
        return result;
    }
    return stack(null);
}
function drawScaled(p,max,preview=false) {
    const scale=Math.min(1,max/Math.max(p.width,p.height));
    const image=raster(Math.max(1,Math.round(p.width*scale)),Math.max(1,Math.round(p.height*scale)));
    const ctx=image.getContext("2d");
    if(preview||p.paper) {
        ctx.fillStyle=p.paper?paperColor(p.paper):"#28282f";ctx.fillRect(0,0,image.width,image.height);
    }
    const keys=new Set(p.layers.flatMap(l=>[...l.paint.keys()]));
    for(const key of keys) {
        const tile=composite(p,key);
        if(!tile)continue;
        const [x,y]=key.split("_").map(Number);
        const a=Math.round(x*EDGE*scale),b=Math.round(y*EDGE*scale);
        ctx.clearRect(a,b,Math.round((x+1)*EDGE*scale)-a,Math.round((y+1)*EDGE*scale)-b);
        ctx.drawImage(tile,a,b,Math.round((x+1)*EDGE*scale)-a,Math.round((y+1)*EDGE*scale)-b);
    }
    return image;
}

class Painter {
    constructor(canvas, changed, warn) {
        Object.assign(this,{canvas,changed,warn,tool:"brush",brush:brushes[0],color:"#922c4a",size:14,opacity:1,
            stabilize:.26, pressureAmount:.82, fillTolerance:20, penOnly:false, tapShortcuts:true, mirror:false,
            cache:new Map(),tips:new Map(),pointers:new Map(),undo:[],redo:[],zoom:1,x:0,y:0,angle:0,rotateGestures:true});
        new ResizeObserver(()=>this.resize()).observe(canvas);
        canvas.addEventListener("pointerdown",e=>this.down(e));
        canvas.addEventListener("pointermove",e=>this.move(e));
        canvas.addEventListener("pointerup",e=>this.up(e));
        canvas.addEventListener("pointercancel",e=>this.up(e,true));
        canvas.addEventListener("wheel",e=>{e.preventDefault();this.zoomAt(this.position(e),this.zoom*Math.exp(-e.deltaY/440));},{passive:false});
    }
    load(project) {
        this.cancel();
        this.project=project;
        this.selection=null;this.marquee=null;this.guide=null;this.mirror=false;this.maskLayer=null;
        this.undo.length=this.redo.length=0;
        this.cache.clear();this.resize(true);
    }
    screenPoint(e) {
        const r=this.canvas.getBoundingClientRect();
        const x=e.clientX-r.left;
        return {x:this.mirror?r.width-x:x,y:e.clientY-r.top};
    }
    unrotate(p) {
        const x=p.x-this.w/2,y=p.y-this.h/2,c=Math.cos(this.angle),s=Math.sin(this.angle);
        return {x:this.w/2+x*c+y*s,y:this.h/2-x*s+y*c};
    }
    position(e) {return this.unrotate(this.screenPoint(e));}
    world(p) {return {x:(p.x-this.x)/this.zoom,y:(p.y-this.y)/this.zoom};}
    resize(reset=false) {
        const w=this.canvas.clientWidth,h=this.canvas.clientHeight;
        if(!this.project||!w||!h)return;
        const d=Math.min(2.5,devicePixelRatio);
        const changed=w!==this.w||h!==this.h||d!==this.dpr;
        if(changed) {
            const center=!reset&&this.w&&this.h?this.world({x:this.w/2,y:this.h/2}):null;
            Object.assign(this,{w,h,dpr:d});
            this.canvas.width=Math.round(w*d);this.canvas.height=Math.round(h*d);
            if(center) {
                this.fitZoom=Math.min(w/(this.project.width+56),h/(this.project.height+56));
                this.zoom=clamp(this.zoom,this.fitZoom*.55,32);
                this.x=w/2-center.x*this.zoom;this.y=h/2-center.y*this.zoom;
            } else {this.fit();return;}
        } else if(reset){this.fit();return;}
        this.renderSoon();
    }
    fit() {
        if(!this.project||!this.w)return;
        const p=this.project;
        this.angle=0;
        this.zoom=this.fitZoom=Math.min(this.w/(p.width+56),this.h/(p.height+56));
        this.x=(this.w-p.width*this.zoom)/2;this.y=(this.h-p.height*this.zoom)/2;
        this.renderSoon();
    }
    zoomAt(p,z) {
        const w=this.world(p);
        this.zoom=Math.min(32,Math.max(this.fitZoom*.55,z));
        this.x=p.x-w.x*this.zoom;this.y=p.y-w.y*this.zoom;
        this.renderSoon();
    }
    renderSoon() {
        if(this.queued)return;
        this.queued=true;
        requestAnimationFrame(()=>{this.queued=false;this.render();});
    }
    render() {
        const p=this.effectPreview??this.project,canvas=this.canvas;
        if(!p||!this.dpr)return;
        const ctx=canvas.getContext("2d"),s=this.zoom*this.dpr,ox=this.x*this.dpr,oy=this.y*this.dpr;
        const sx=x=>Math.round(ox+x*s),sy=y=>Math.round(oy+y*s);
        ctx.clearRect(0,0,canvas.width,canvas.height);
        ctx.save();
        if(this.mirror){ctx.translate(canvas.width,0);ctx.scale(-1,1);}
        if(this.angle){ctx.translate(canvas.width/2,canvas.height/2);ctx.rotate(this.angle);ctx.translate(-canvas.width/2,-canvas.height/2);}
        ctx.beginPath();ctx.rect(sx(0),sy(0),sx(p.width)-sx(0),sy(p.height)-sy(0));ctx.clip();
        if(!this.checker) {
            const image=raster(30,30),a=image.getContext("2d");
            a.fillStyle="#d8d4d9";a.fillRect(0,0,30,30);a.fillStyle="#b4afb9";a.fillRect(0,15,15,15);a.fillRect(15,0,15,15);
            this.checker=ctx.createPattern(image,"repeat");
        }
        ctx.fillStyle=this.checker;ctx.fillRect(sx(0),sy(0),sx(p.width)-sx(0),sy(p.height)-sy(0));
        const corners=[{x:0,y:0},{x:this.w,y:0},{x:0,y:this.h},{x:this.w,y:this.h}].map(point=>this.world(this.unrotate(point)));
        const x0=Math.max(0,Math.floor(Math.min(...corners.map(p=>p.x))/EDGE)),y0=Math.max(0,Math.floor(Math.min(...corners.map(p=>p.y))/EDGE));
        const x1=Math.min(Math.ceil(p.width/EDGE),Math.ceil(Math.max(...corners.map(p=>p.x))/EDGE));
        const y1=Math.min(Math.ceil(p.height/EDGE),Math.ceil(Math.max(...corners.map(p=>p.y))/EDGE));
        ctx.imageSmoothingEnabled=s<6;
        for(let y=y0;y<y1;y++) for(let x=x0;x<x1;x++) {
            const key=xyKey(x,y);
            if(!this.cache.has(key)) {
                if(this.cache.size>=350)this.cache.delete(this.cache.keys().next().value);
                this.cache.set(key,composite(p,key));
            }
            const tile=this.cache.get(key),a=sx(x*EDGE),b=sy(y*EDGE),w=sx((x+1)*EDGE)-a,h=sy((y+1)*EDGE)-b;
            if(tile&&w&&h) ctx.drawImage(tile,a,b,w,h);
            else if(p.paper) {ctx.fillStyle=paperColor(p.paper);ctx.fillRect(a,b,w,h);}
        }
        drawOnion(ctx,ox,oy,s);
        if(!this.playing)this.drawOverlay(ctx,ox,oy,s);
        ctx.restore();
    }
    selectionBounds(shape=this.selection) {
        const {width,height}=this.project;
        if(!shape)return {x:0,y:0,w:width,h:height};
        const xs=shape.points.map(p=>p.x),ys=shape.points.map(p=>p.y);
        const x=clamp(Math.floor(Math.min(...xs)),0,width),y=clamp(Math.floor(Math.min(...ys)),0,height);
        return {x,y,w:clamp(Math.ceil(Math.max(...xs)),x,width)-x,h:clamp(Math.ceil(Math.max(...ys)),y,height)-y};
    }
    trace(ctx, shape, offsetX=0, offsetY=0) {
        if(shape.kind==="lasso") {
            const first=shape.points[0];
            ctx.moveTo(first.x+offsetX,first.y+offsetY);
            for(let i=1;i<shape.points.length;i++)ctx.lineTo(shape.points[i].x+offsetX,shape.points[i].y+offsetY);
            ctx.closePath();
            return;
        }
        const [a,b]=shape.points,x=Math.min(a.x,b.x)+offsetX,y=Math.min(a.y,b.y)+offsetY;
        const w=Math.abs(a.x-b.x),h=Math.abs(a.y-b.y);
        if(shape.kind==="ellipse")ctx.ellipse(x+w/2,y+h/2,w/2,h/2,0,0,Math.PI*2);
        else ctx.rect(x,y,w,h);
    }
    clipSelection(ctx, dx, dy) {
        ctx.beginPath();
        this.trace(ctx,this.selection,dx,dy);
        ctx.clip();
    }
    drawOverlay(ctx,ox,oy,scale) {
        const selection=this.marquee??this.selection,p=this.project;
        if(!selection&&!this.guide)return;
        ctx.save();ctx.translate(ox,oy);ctx.scale(scale,scale);
        if(this.guide) {
            ctx.beginPath();
            for(const f of this.guide==="thirds"?[1/3,2/3]:[.5]) {
                ctx.moveTo(p.width*f,0);ctx.lineTo(p.width*f,p.height);
                ctx.moveTo(0,p.height*f);ctx.lineTo(p.width,p.height*f);
            }
            ctx.strokeStyle="#817c85";ctx.lineWidth=1.35/scale;ctx.stroke();
        }
        if(selection) {
            ctx.beginPath();this.trace(ctx,selection);
            ctx.lineWidth=2/scale;ctx.strokeStyle="#1b1720";ctx.stroke();
            ctx.setLineDash([5/scale,4/scale]);
            ctx.strokeStyle="#fff4f6";ctx.stroke();
        }
        ctx.restore();
    }
    pressure(e) {
        return e.pointerType==="pen"?lerp(1,Math.pow(clamp(e.pressure,.045,1),.83),this.pressureAmount):1;
    }
    down(e) {
        if(this.playing)return;
        if(e.button!==0||!this.project)return;
        if(this.stroke?.pen&&e.pointerType==="touch")return;
        this.canvas.setPointerCapture(e.pointerId);
        const here=this.screenPoint(e);
        this.pointers.set(e.pointerId,here);
        if(this.pointers.size===1)this.gesture={time:performance.now(),origins:new Map(),count:1,moved:false};
        this.gesture?.origins.set(e.pointerId,here);
        if(this.pointers.size>1){
            this.pinch=true;this.cancel();this.marquee=null;this.renderSoon();
            if(this.gesture)this.gesture.count=Math.max(this.gesture.count,this.pointers.size);
            return;
        }
        const p=this.world(this.unrotate(here)), doc=this.project;
        if(p.x<0||p.y<0||p.x>=doc.width||p.y>=doc.height||this.tool==="pan")return;
        if(this.penOnly&&e.pointerType==="touch")return;
        if(this.tool==="eyedropper") {
            const x=Math.floor(p.x),y=Math.floor(p.y),tile=composite(doc,xyKey(Math.floor(x/EDGE),Math.floor(y/EDGE)));
            const b=tile?.getContext("2d").getImageData(x%EDGE,y%EDGE,1,1).data;
            if(b?.[3]) this.picked?.("#"+[...b.slice(0,3)].map(v=>v.toString(16).padStart(2,"0")).join(""));
            else if(doc.paper) this.picked?.("#"+(doc.paper&0xffffff).toString(16).padStart(6,"0"));
            return;
        }
        if(["rectangle","ellipse","lasso"].includes(this.tool)) {
            this.marquee={kind:this.tool,points:[p,p]};this.renderSoon();return;
        }
        const l=activeLayer(doc);
        if(!l||l.isGroup||l.text||l.locked||!l.visible) {this.warn("Choose a visible, unlocked paint layer.");return;}
        const mask=this.maskLayer===l.id&&l.mask;
        if(this.tool==="fill"){
            if(mask)this.warn("Use the brush or eraser on a mask.");
            else this.fill(l,Math.floor(p.x),Math.floor(p.y));
            return;
        }
        const pressure=this.pressure(e);
        this.stroke={layer:l,map:mask?l.masks:l.paint,mask,tiles:new Map(),last:p,target:p,pressure,remainder:0,
            pen:e.pointerType==="pen",picked:null,travel:0,input:p,inputTime:e.timeStamp};
        if(this.tool==="smudge"||this.tool==="brush"&&this.brush.mix)this.loadSample(p,1);
        if(this.tool!=="smudge")this.dab(p,pressure);
        this.drawStrokeSoon();
    }
    move(e) {
        const before=this.pointers.get(e.pointerId);
        if(!before)return;
        const after=this.screenPoint(e);
        const start=this.gesture?.origins.get(e.pointerId);
        if(start&&Math.hypot(start.x-after.x,start.y-after.y)>10)this.gesture.moved=true;
        if(this.pointers.size>=2) {
            const other=[...this.pointers].find(([id])=>id!==e.pointerId)[1];
            const dist=Math.hypot(before.x-other.x,before.y-other.y),next=Math.hypot(after.x-other.x,after.y-other.y);
            if(dist>5&&next>5&&this.gesture?.moved) {
                const middle=p=>({x:(p.x+other.x)/2,y:(p.y+other.y)/2});
                const anchor=this.world(this.unrotate(middle(before)));
                if(this.rotateGestures) this.angle=(this.angle+Math.atan2(after.y-other.y,after.x-other.x)-Math.atan2(before.y-other.y,before.x-other.x))%(2*Math.PI);
                this.zoom=clamp(this.zoom*next/dist,this.fitZoom*.55,32);
                const pivot=this.unrotate(middle(after));
                this.x=pivot.x-anchor.x*this.zoom;this.y=pivot.y-anchor.y*this.zoom;this.renderSoon();
            }
        } else if(this.tool==="pan"&&!this.pinch) {
            const a=this.unrotate(after),b=this.unrotate(before);
            this.x+=a.x-b.x;this.y+=a.y-b.y;this.renderSoon();
        } else if(!this.pinch&&this.marquee) {
            const p=this.world(this.unrotate(after)),m=this.marquee;
            if(m.kind==="lasso") {
                const last=m.points.at(-1);
                if(m.points.length<4096&&Math.hypot(last.x-p.x,last.y-p.y)*this.zoom>1.8)m.points.push(p);
            } else m.points[1]=p;
            this.renderSoon();
        } else if(!this.pinch&&this.stroke) {
            const batch=e.getCoalescedEvents?.()??[];
            for(const event of batch.length?batch:[e]){
                const s=this.stroke;
                s.target=this.world(this.position(event));
                const distance=Math.hypot(s.target.x-s.last.x,s.target.y-s.last.y)*this.zoom;
                const follow=1-this.stabilize*(1-Math.min(.72,distance/150));
                const p={x:lerp(s.last.x,s.target.x,follow),y:lerp(s.last.y,s.target.y,follow)};
                let pressure=this.pressure(event);
                const speed=event.pointerType==="touch"&&this.tool==="brush"?(this.brush.speed??0):0;
                if(speed) {
                    const px=Math.hypot(s.target.x-s.input.x,s.target.y-s.input.y)*this.zoom;
                    pressure=lerp(1,1-cap(px/Math.max(4,event.timeStamp-s.inputTime)/2.5)*.72,speed);
                }
                s.input=s.target;s.inputTime=event.timeStamp;
                this.extend(p,lerp(s.pressure,pressure,.56));
            }
            this.drawStrokeSoon();
        }
        this.pointers.set(e.pointerId,after);
    }
    extend(p,pressure) {
        const s=this.stroke,prev=s.last,length=Math.hypot(p.x-prev.x,p.y-prev.y);
        if(length<.05)return;
        const tip=this.tool==="eraser"?eraserTip:this.brush;
        const step=Math.max(.65,this.size*tip.spacing*(.48+pressure*.52));
        if(this.tool==="smudge"||this.tool==="brush"&&tip.mix)this.loadSample(p,.25);
        const turn=Math.atan2(p.y-prev.y,p.x-prev.x);
        let at=Math.max(0,step-s.remainder);
        for(;at<=length;at+=step) {
            const f=at/length;
            this.dab({x:prev.x+(p.x-prev.x)*f,y:prev.y+(p.y-prev.y)*f},lerp(s.pressure,pressure,f),turn,s.travel+at);
        }
        s.remainder=Math.max(0,length-at+step);s.last=p;s.pressure=pressure;s.travel+=length;
    }
    tip(brush=this.tool==="eraser"?eraserTip:this.brush,color=this.color) {
        const key=[brush.id,brush.hardness,brush.grain,brush.shape,color].join(":");
        if(this.tips.has(key))return this.tips.get(key);
        if(this.tips.size>=34)this.tips.delete(this.tips.keys().next().value);
        const tile=makeTip(brush,color);this.tips.set(key,tile);return tile;
    }
    loadSample(p,amount) {
        const s=this.stroke,x=Math.floor(p.x),y=Math.floor(p.y);
        if(x<0||y<0||x>=this.project.width||y>=this.project.height)return;
        const key=xyKey(Math.floor(x/EDGE),Math.floor(y/EDGE));
        const t=this.tool==="brush"&&s.tiles.has(key)?s.tiles.get(key).orig:s.layer.paint.get(key);
        const b=t?tileImage(t).getContext("2d").getImageData(x%EDGE,y%EDGE,1,1).data:null;
        if(!b?.[3])return;
        if(!s.picked)s.picked=Array.from(b);
        else for(let i=0;i<4;i++)s.picked[i]=lerp(s.picked[i],b[i],amount);
    }
    dab(p,pressure,turn=0,travel=0) {
        const s=this.stroke,doc=this.project;
        const brushing=this.tool!=="eraser", smudge=this.tool==="smudge";
        if(smudge&&!s.picked)return;
        const q=brushing?this.brush:eraserTip;
        const taper=this.tool==="brush"?q.taper??0:0;
        const start=taper?lerp(.15,1,cap(travel/Math.max(1,this.size*taper))**.55):1;
        const diameter=Math.max(1,this.size*(.22+pressure*.78)*start),r=diameter/2;
        const extent=q.shape==="chisel"?r*1.42:r;
        let color=smudge?"#"+s.picked.slice(0,3).map(v=>Math.round(v/8)*8).map(v=>Math.min(255,v).toString(16).padStart(2,"0")).join(""):this.color;
        if(this.tool==="brush"&&q.mix&&s.picked&&!s.mask) {
            const rgb=parseInt(this.color.slice(1),16),base=[rgb>>>16,(rgb>>>8)&255,rgb&255];
            color="#"+base.map((v,i)=>Math.min(255,Math.round(lerp(v,s.picked[i],q.mix*s.picked[3]/255)/8)*8).toString(16).padStart(2,"0")).join("");
        }
        if(s.mask) {
            const rgb=parseInt(color.slice(1),16);
            const n=Math.round(.2126*(rgb>>>16)+.7152*((rgb>>>8)&255)+.0722*(rgb&255));
            color=brushing?"#"+n.toString(16).padStart(2,"0").repeat(3):"#ffffff";
        }
        const tip=this.tip(q,color);
        const tx=Math.max(0,Math.floor((p.x-extent)/EDGE)),ty=Math.max(0,Math.floor((p.y-extent)/EDGE));
        const ex=Math.min(Math.ceil(doc.width/EDGE)-1,Math.floor((p.x+extent)/EDGE)),ey=Math.min(Math.ceil(doc.height/EDGE)-1,Math.floor((p.y+extent)/EDGE));
        for(let y=ty;y<=ey;y++)for(let x=tx;x<=ex;x++) {
            const key=xyKey(x,y);
            if(!s.tiles.has(key)) {
                const orig=s.map.get(key);
                if(!s.mask&&((s.layer.alphaLock&&!orig)||(this.tool==="eraser"&&(!orig||s.layer.alphaLock))))continue;
                s.tiles.set(key,{orig,mask:raster(),image:raster(),dirty:true});
            }
            const t=s.tiles.get(key),c=t.mask.getContext("2d");
            c.save();
            c.globalAlpha=smudge ? .25*s.picked[3]/255 : lerp(1,pressure,q.pressureFlow??1)*q.flow;
            c.translate(p.x-x*EDGE,p.y-y*EDGE);
            c.rotate(q.angle*Math.PI/180+(q.shape==="bristle"?turn:0));
            c.drawImage(tip,-r,-r*q.roundness,diameter,diameter*q.roundness);
            c.restore();t.dirty=true;
        }
    }
    drawStrokeSoon() {
        if(this.strokeFrame)return;
        this.strokeFrame=requestAnimationFrame(()=>{
            this.strokeFrame=0;
            if(this.stroke)this.update();
        });
    }
    update() {
        const s=this.stroke;
        for(const [key,t] of s.tiles) {
            if(!t.dirty)continue;
            const c=t.image.getContext("2d");
            c.globalAlpha=1;c.globalCompositeOperation="source-over";c.clearRect(0,0,EDGE,EDGE);
            if(t.orig)c.drawImage(tileImage(t.orig),0,0);
            else if(s.mask){c.fillStyle="#fff";c.fillRect(0,0,EDGE,EDGE);}
            c.save();
            if(this.selection) {
                const [tx,ty]=key.split("_").map(Number);
                this.clipSelection(c,-tx*EDGE,-ty*EDGE);
            }
            c.globalCompositeOperation=s.mask?"source-over":this.tool==="eraser"?"destination-out":s.layer.alphaLock?"source-atop":"source-over";
            c.globalAlpha=this.opacity;c.drawImage(t.mask,0,0);
            c.restore();
            delete t.alpha;
            s.map.set(key,t);this.cache.delete(key);t.dirty=false;
        }
        this.renderSoon();
    }
    cancel() {
        if(!this.stroke)return;
        for(const [key,t] of this.stroke.tiles) {
            if(t.orig)this.stroke.map.set(key,t.orig);else this.stroke.map.delete(key);
            this.cache.delete(key);
        }
        this.stroke=null;this.renderSoon();
    }
    up(e,cancelled=false) {
        if(!this.pointers.delete(e.pointerId))return;
        if(cancelled){this.cancel();this.marquee=null;if(this.gesture)this.gesture.moved=true;}
        if(this.pointers.size)return;
        if(this.pinch) {
            const g=this.gesture;
            this.pinch=false;this.gesture=null;
            if(this.tapShortcuts&&g&&!g.moved&&performance.now()-g.time<330){
                if(g.count===2)this.step();
                else if(g.count===3)this.step(true);
            }
            this.renderSoon();return;
        }
        this.gesture=null;
        if(this.marquee) {
            const m=this.marquee;
            this.marquee=null;
            const bounds=this.selectionBounds(m);
            if(bounds.w>1&&bounds.h>1)this.selection=m;
            this.renderSoon();return;
        }
        const s=this.stroke;
        if(s) {this.extend(s.target,s.pressure);this.update();}
        this.stroke=null;
        if(!s?.tiles.size)return;
        const patches=[...s.tiles].map(([key,t])=>[key,t.orig,{image:t.image}]);
        for(const [key,,tile] of patches)s.map.set(key,tile);
        this.tileHistory(s.layer,patches,s.map);
    }
    fill(l,x,y) {
        const p=this.project;
        if(p.width*p.height>4500000){this.warn("Fill supports canvases up to 4.5 megapixels.");return;}
        const mark=raster(p.width,p.height),c=mark.getContext("2d",{willReadFrequently:true});
        for(const [key,t]of l.paint){const [tx,ty]=key.split("_").map(Number);c.drawImage(tileImage(t),tx*EDGE,ty*EDGE);}
        const b=c.getImageData(0,0,p.width,p.height),pix=new Uint32Array(b.data.buffer),start=y*p.width+x,target=pix[start];
        if(l.alphaLock&&!(target>>>24))return;
        const n=parseInt(this.color.slice(1),16),opacity=l.alphaLock?target>>>24:Math.round(this.opacity*255);
        const value=((opacity<<24)|((n&255)<<16)|(n&0xff00)|(n>>>16))>>>0;
        if(target===value&&this.fillTolerance===0)return;
        const selection=this.selectionMask(p.width,p.height);
        if(selection&&!selection[start*4+3])return;
        const queue=new Int32Array(pix.length),keys=new Set();
        const seen=new Uint8Array(pix.length),r0=target&255,g0=(target>>>8)&255,b0=(target>>>16)&255,a0=target>>>24;
        const tolerance=this.fillTolerance**2*4;
        const matches=i=>{
            if(seen[i]||selection&&!selection[i*4+3])return false;
            const now=pix[i],a=now>>>24;
            if(l.alphaLock&&a===0)return false;
            return ((now&255)-r0)**2+(((now>>>8)&255)-g0)**2+(((now>>>16)&255)-b0)**2+(a-a0)**2<=tolerance;
        };
        let end=0;const add=i=>{pix[i]=l.alphaLock?((pix[i]&0xff000000)|(value&0xffffff))>>>0:value;queue[end++]=i;};add(start);
        seen[start]=1;
        const visit=i=>{if(matches(i)){seen[i]=1;add(i);}};
        for(let k=0;k<end;k++) {
            const i=queue[k],px=i%p.width,py=Math.floor(i/p.width);
            keys.add(xyKey(Math.floor(px/EDGE),Math.floor(py/EDGE)));
            if(px>0)visit(i-1);
            if(px+1<p.width)visit(i+1);
            if(py>0)visit(i-p.width);
            if(py+1<p.height)visit(i+p.width);
        }
        c.putImageData(b,0,0);
        const patches=[];
        for(const key of keys) {
            const [tx,ty]=key.split("_").map(Number),image=raster(),next={image};
            image.getContext("2d").drawImage(mark,-tx*EDGE,-ty*EDGE);
            patches.push([key,l.paint.get(key),next]);l.paint.set(key,next);this.cache.delete(key);
        }
        this.tileHistory(l,patches);this.renderSoon();
    }
    selectionMask(w,h) {
        if(!this.selection)return null;
        const image=raster(w,h),ctx=image.getContext("2d",{willReadFrequently:true});
        ctx.fillStyle="#fff";ctx.beginPath();this.trace(ctx,this.selection);ctx.fill();
        return ctx.getImageData(0,0,w,h).data;
    }
    editableLayer() {
        const l=activeLayer(this.project);
        if(!l||l.locked||l.isGroup||l.text||!l.visible)throw new Error("Select a visible, unlocked paint layer.");
        if(this.maskLayer===l.id)throw new Error("Switch back to painting pixels first.");
        return l;
    }
    transformRegion(kind, ox=0, oy=0) {
        const l=this.editableLayer(),doc=this.project,area=this.selectionBounds();
        const {x,y,w,h}=area;
        if(!w||!h)return;
        if(w*h>4500000)throw new Error("Select an area up to 4.5 megapixels to transform on the phone.");
        const source=raster(w,h), read=source.getContext("2d");
        if(this.selection)this.clipSelection(read,-x,-y);
        for(const [key,t] of l.paint) {
            const [tx,ty]=key.split("_").map(Number),px=tx*EDGE,py=ty*EDGE;
            if(px<x+w&&px+EDGE>x&&py<y+h&&py+EDGE>y)read.drawImage(tileImage(t),px-x,py-y);
        }
        const rotated=kind==="rotate";
        const content=raster(rotated?h:w,rotated?w:h),d=content.getContext("2d");
        if(kind==="horizontal"){d.translate(w,0);d.scale(-1,1);}
        if(kind==="vertical"){d.translate(0,h);d.scale(1,-1);}
        if(rotated){d.translate(h,0);d.rotate(Math.PI/2);}
        d.drawImage(source,0,0);
        const dx=x+Math.round(ox),dy=y+Math.round(oy),patches=[];
        const endX=Math.min(doc.width,Math.max(x+w,dx+content.width)),endY=Math.min(doc.height,Math.max(y+h,dy+content.height));
        for(let py=Math.max(0,Math.floor(Math.min(y,dy)/EDGE));py*EDGE<endY;py++)
        for(let px=Math.max(0,Math.floor(Math.min(x,dx)/EDGE));px*EDGE<endX;px++) {
            const key=xyKey(px,py),before=l.paint.get(key),image=raster(),ctx=image.getContext("2d");
            const left=px*EDGE,top=py*EDGE;
            const reaches=left<dx+content.width&&left+EDGE>dx&&top<dy+content.height&&top+EDGE>dy;
            if(!before&&!reaches)continue;
            if(before)ctx.drawImage(tileImage(before),0,0);
            ctx.save();
            if(this.selection)this.clipSelection(ctx,-left,-top);
            ctx.clearRect(x-left,y-top,w,h);
            ctx.restore();
            if(reaches)ctx.drawImage(content,dx-left,dy-top);
            patches.push([key,before,{image}]);l.paint.set(key,{image});this.cache.delete(key);
        }
        const original=this.selection;
        if(original) {
            const flip=p=>kind==="horizontal"?{x:x+w-(p.x-x),y:p.y}:
                kind==="vertical"?{x:p.x,y:y+h-(p.y-y)}:
                rotated?{x:x+h-(p.y-y),y:y+(p.x-x)}:{x:p.x+ox,y:p.y+oy};
            this.selection={...original,points:original.points.map(flip)};
        }
        if(patches.length)this.tileHistory(l,patches);
        this.renderSoon();
    }
    calculateEffect(kind,amount,palette) {
        const l=this.editableLayer(),patches=[];
        const change=cap(Math.abs(amount)/100);
        const hue=(amount+360)%360;
        const saturation=kind==="saturation"?Math.max(0,1+amount/100):1;
        const tone=kind==="contrast"?1+amount/100:1;
        const exposure=kind==="brightness"?amount*2.55:0;
        const css=kind==="hue"?"hue-rotate("+hue+"deg)":null;
        const bounds=this.selectionBounds();
        const keys=new Set(l.paint.keys());
        const sigma=kind==="blur"?Math.max(0,amount):0,padding=Math.ceil(sigma*3);
        if(padding)for(const key of l.paint.keys()) {
            const [x,y]=key.split("_").map(Number),reach=Math.ceil(padding/EDGE);
            for(let dy=-reach;dy<=reach;dy++)for(let dx=-reach;dx<=reach;dx++) {
                const tx=x+dx,ty=y+dy;
                if(tx>=0&&ty>=0&&tx*EDGE<this.project.width&&ty*EDGE<this.project.height)keys.add(xyKey(tx,ty));
            }
        }
        const targets=[...keys].filter(key=>{
            const [x,y]=key.split("_").map(Number);
            return x*EDGE<bounds.x+bounds.w&&(x+1)*EDGE>bounds.x&&y*EDGE<bounds.y+bounds.h&&(y+1)*EDGE>bounds.y;
        });
        if(targets.length>180)throw new Error("Select a smaller area or apply the effect on Windows.");
        const ramp=palette?.map(hex=>[1,3,5].map(index=>parseInt(hex.slice(index,index+2),16)));
        for(const key of targets) {
            const before=l.paint.get(key);
            const [tx,ty]=key.split("_").map(Number),image=raster(),ctx=image.getContext("2d",{willReadFrequently:true});
            if(before)ctx.drawImage(tileImage(before),0,0);
            const effect=raster(),draw=effect.getContext("2d",{willReadFrequently:true});
            if(sigma) {
                const source=raster(EDGE+padding*2,EDGE+padding*2),context=source.getContext("2d"),reach=Math.ceil(padding/EDGE);
                for(let dy=-reach;dy<=reach;dy++)for(let dx=-reach;dx<=reach;dx++) {
                    const tile=l.paint.get(xyKey(tx+dx,ty+dy));
                    if(tile)context.drawImage(tileImage(tile),padding+dx*EDGE,padding+dy*EDGE);
                }
                draw.filter=`blur(${sigma}px)`;draw.drawImage(source,-padding,-padding);
            } else if(css) {draw.filter=css;draw.drawImage(image,0,0);}
            else {
                const result=ctx.getImageData(0,0,EDGE,EDGE),d=result.data;
                for(let i=0;i<d.length;i+=4) {
                    if(!d[i+3])continue;
                    const gray=d[i]*.2126+d[i+1]*.7152+d[i+2]*.0722;
                    for(let c=0;c<3;c++) {
                        const old=d[i+c];
                        switch(kind) {
                            case "gray":d[i+c]=lerp(old,gray,change);break;
                            case "invert":d[i+c]=lerp(old,255-old,change);break;
                            case "saturation":d[i+c]=gray+(old-gray)*saturation;break;
                            case "levels":d[i+c]=255*cap((old-amount)/(255-2*amount));break;
                            case "gamma":d[i+c]=255*(old/255)**(100/amount);break;
                            case "posterize":d[i+c]=Math.round(old*(amount-1)/255)*255/(amount-1);break;
                            case "gradient":{
                                const t=gray/127.5,index=t>=1?1:0;
                                d[i+c]=lerp(old,lerp(ramp[index][c],ramp[index+1][c],t-index),change);break;
                            }
                            default:d[i+c]=(old-127.5)*tone+127.5+exposure;
                        }
                    }
                }
                draw.putImageData(result,0,0);
            }
            if(this.selection) {
                ctx.save();this.clipSelection(ctx,-tx*EDGE,-ty*EDGE);
                ctx.clearRect(0,0,EDGE,EDGE);ctx.drawImage(effect,0,0);ctx.restore();
            }
            patches.push([key,before,{image:this.selection?image:effect}]);
        }
        return {layer:l,patches};
    }
    applyEffect(kind,amount,palette) {
        const {layer:l,patches}=this.calculateEffect(kind,amount,palette);
        if(!patches.length)return false;
        for(const [key,,after] of patches){l.paint.set(key,after);this.cache.delete(key);}
        this.tileHistory(l,patches);this.renderSoon();
        return true;
    }
    tileHistory(l,patches,map=l.paint) {
        this.record(redo=>{
            for(const [key,before,after] of patches) {
                const item=redo?after:before;
                if(item)map.set(key,item);else map.delete(key);
            }
        },patches.length*BYTES*2);
    }
    record(run,cost=0) {
        this.undo.push({run,cost});this.redo.length=0;
        let sum=this.undo.reduce((a,i)=>a+i.cost,0);
        while(this.undo.length>1&&(this.undo.length>40||sum>28000000))sum-=this.undo.shift().cost;
        this.changed();
    }
    step(redo=false) {
        if(this.stroke)return;
        const [front,back]=redo?[this.redo,this.undo]:[this.undo,this.redo],entry=front.pop();
        if(entry){entry.run(redo);back.push(entry);this.cache.clear();this.renderSoon();this.changed();}
    }
}
