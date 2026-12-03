"use strict";

const frameImages=new WeakMap();
const frameHistory=new Map();
const onion={enabled:true,previous:1,next:1,opacity:.35};
let playback=null,frameRefresh;

function frameImage(project,kind) {
    let images=frameImages.get(project);
    if(!images){images=new Map();frameImages.set(project,images);}
    if(!images.has(kind)) {
        const ghost=kind!=="thumb";
        const canvas=drawScaled(ghost?{...project,paper:0}:project,ghost?768:96,!ghost);
        if(ghost){
            const context=canvas.getContext("2d");
            context.globalCompositeOperation="source-in";
            context.fillStyle=kind==="previous"?"#ec5279":"#46cacc";
            context.fillRect(0,0,canvas.width,canvas.height);
        }
        images.set(kind,canvas);
    }
    return images.get(kind);
}

function invalidateFrame(project) {
    frameImages.delete(project);
    clearTimeout(frameRefresh);
    frameRefresh=setTimeout(()=>{if(!current?.animation||playback)return;renderTimeline();},240);
}

function animationSnapshot(clip) {
    return {...clip,frames:clip.frames.map(frame=>({...frame,project:snapshot(frame.project)}))};
}

function drawOnion(context,x,y,scale) {
    const clip=current?.animation;
    if(!clip||!onion.enabled||playback)return;
    const {index,frames}=clip,project=frames[index].project;
    context.save();
    for(const [kind,step,count] of [["previous",-1,onion.previous],["next",1,onion.next]]) {
        for(let distance=count;distance>0;distance--) {
            const frame=frames[index+distance*step];
            if(!frame)continue;
            context.globalAlpha=onion.opacity/distance;
            context.drawImage(frameImage(frame.project,kind),x,y,project.width*scale,project.height*scale);
        }
    }
    context.restore();
}

function showFrame(project) {
    painter.project=project;
    painter.cache.clear();
    painter.renderSoon();
}

function selectFrame(index) {
    stopAnimation();
    const clip=current.animation,next=clip.frames[index];
    if(!next||next.project===current.project)return;
    painter.cancel();
    frameHistory.delete(current.project);
    const undo=painter.undo.slice(),redo=painter.redo.slice(),cost=[...undo,...redo].reduce((sum,entry)=>sum+entry.cost,0);
    frameHistory.set(current.project,{undo,redo,cost});
    let total=[...frameHistory.values()].reduce((sum,history)=>sum+history.cost,0);
    while(frameHistory.size>4||frameHistory.size>1&&total>56000000) {
        const oldest=frameHistory.keys().next().value;
        total-=frameHistory.get(oldest).cost;frameHistory.delete(oldest);
    }
    clip.index=index;
    current.project=next.project;
    const history=frameHistory.get(next.project);
    painter.undo=history?.undo.slice()??[];painter.redo=history?.redo.slice()??[];
    painter.selection=null;painter.marquee=null;painter.maskLayer=null;
    showFrame(next.project);changed();renderTimeline(true);status();
}

function addFrame(duplicate) {
    stopAnimation();
    const clip=current.animation,active=clip.frames[clip.index],p=active.project;
    if(clip.frames.length>=frameLimit)throw new Error(`This animation already has ${frameLimit} frames.`);
    const next=duplicate?snapshot(p):{...newPainting(clip.title,p.width,p.height,!p.paper),paper:p.paper,dpi:p.dpi};
    const frame=frameOf(next);
    if(duplicate)frame.exposure=active.exposure;
    clip.frames.splice(clip.index+1,0,frame);
    selectFrame(clip.index+1);
}

function frameSettings(index) {
    stopAnimation();selectFrame(index);
    const clip=current.animation,frame=clip.frames[index],exposure=field("Hold (frames)","number",frame.exposure),actions=el("div","","row");
    const move=direction=>{
        const target=index+direction;
        if(!clip.frames[target])return;
        [clip.frames[index],clip.frames[target]]=[clip.frames[target],clip.frames[index]];
        clip.index=target;close();changed();renderTimeline(true);painter.renderSoon();
    };
    actions.append(btn("Duplicate",()=>{close();addFrame(true);}),btn("Move left",()=>move(-1)),btn("Move right",()=>move(1)));
    const remove=btn("Delete frame…",()=>show("Delete frame?",btn("Delete frame",()=>{
        close();clip.frames.splice(index,1);selectFrame(Math.min(index,clip.frames.length-1));
    },"accent"),btn("Cancel",close)));
    remove.disabled=clip.frames.length===1;
    show(`Frame ${index+1}`,exposure.tile,btn("Apply",()=>{
        const value=Number(exposure.input.value);
        if(!Number.isInteger(value)||value<1||value>120)throw new Error("Hold for 1 to 120 frames.");
        frame.exposure=value;changed();close();renderTimeline();
    },"accent"),actions,remove);
}

function renderTimeline(scroll=false) {
    const clip=current?.animation;
    $("timeline").hidden=!clip;
    if(!clip)return;
    const tray=$("frames"),offset=tray.scrollLeft;
    tray.replaceChildren();
    for(const [index,frame] of clip.frames.entries()) {
        const card=btn("",()=>selectFrame(index),"frame"),handle=btn("⋯",()=>frameSettings(index),"frame-menu"),item=el("div","","frame-cell");
        card.setAttribute("aria-label",`Frame ${index+1}`);
        card.setAttribute("aria-pressed",String(index===clip.index));
        card.append(frameImage(frame.project,"thumb"),el("span",frame.exposure>1?`${index+1} · ×${frame.exposure}`:String(index+1)));
        handle.setAttribute("aria-label",`Frame ${index+1} options`);
        item.append(card,handle);tray.append(item);
    }
    const insert=btn("+",()=>addFrame(false),"frame frame-add");
    insert.setAttribute("aria-label","Add blank frame");tray.append(insert);
    tray.scrollLeft=offset;
    if(scroll)tray.querySelector('[aria-pressed="true"]')?.scrollIntoView({block:"nearest",inline:"nearest"});
    $("onion-skin").setAttribute("aria-pressed",String(onion.enabled));
    $("timeline-settings").textContent=`${clip.fps} fps`;
    playIcon();
}

function playIcon() {
    const control=$("play-animation");control.replaceChildren();
    icon(control,playback?"stop":"play");
    control.setAttribute("aria-label",playback?"Stop animation":"Play animation");
}

function stopAnimation() {
    if(!playback)return;
    cancelAnimationFrame(playback.request);playback=null;painter.playing=false;
    if(current?.animation)showFrame(current.project);
    playIcon();
}

function playAnimation() {
    if(playback){stopAnimation();return;}
    const clip=current?.animation;
    if(!clip||clip.frames.length<2){notice("Add a second frame to play the animation.");return;}
    painter.cancel();painter.playing=true;
    const ends=[];let total=0;
    for(const frame of clip.frames){total+=frame.exposure;ends.push(total);}
    playback={request:0};playIcon();
    let start;
    function tick(now) {
        if(!playback)return;
        start??=now;
        let unit=(now-start)*clip.fps/1000;
        if(!clip.loop&&unit>=total){stopAnimation();return;}
        unit%=total;
        const project=clip.frames[ends.findIndex(end=>end>unit)].project;
        if(painter.project!==project)showFrame(project);
        playback.request=requestAnimationFrame(tick);
    }
    showFrame(clip.frames[0].project);
    playback.request=requestAnimationFrame(tick);
}

function timelineSettings() {
    stopAnimation();
    const clip=current.animation,rate=field("Frames per second","number",clip.fps),loop=check("Loop playback",clip.loop);
    const before=field("Previous frames","number",onion.previous),after=field("Next frames","number",onion.next),alpha=field("Onion opacity (%)","number",Math.round(onion.opacity*100));
    show("Animation",rate.tile,loop.tag,before.tile,after.tile,alpha.tile,btn("Apply",()=>{
        const [fps,previous,next,opacity]=[rate,before,after,alpha].map(({input})=>Number(input.value));
        if(![fps,previous,next,opacity].every(Number.isInteger)||fps<1||fps>60||previous<0||previous>3||next<0||next>3||opacity<1||opacity>100)
            throw new Error("Use 1–60 fps, 0–3 neighboring frames, and 1–100% opacity.");
        Object.assign(onion,{previous,next,opacity:opacity/100});prefs.onion={...onion};savePrefs();Object.assign(clip,{fps,loop:loop.input.checked});
        close();changed();renderTimeline();painter.renderSoon();
    },"accent"));
}

async function exportAnimation() {
    const clip=animationSnapshot(current.animation);
    stopAnimation();close();notice("Rendering animation…");
    const blob=await animatedPng(clip);
    const name=clip.title.replace(/[<>:"/\\|?*\u0000-\u001f]/g,"_").slice(0,100)||"Animation";
    if((await call("export",{name:name+".png",type:"image/png"},blob)).status===200)notice("Animated PNG saved");
}

function bindTimeline() {
    if(prefs.onion)Object.assign(onion,prefs.onion);
    on($("play-animation"),playAnimation);
    on($("onion-skin"),()=>{onion.enabled=!onion.enabled;prefs.onion={...onion};savePrefs();renderTimeline();painter.renderSoon();});
    on($("timeline-settings"),timelineSettings);
}
