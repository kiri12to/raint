"use strict";
const $=id=>document.getElementById(id);
const paths={
    sync:"M20 7v5h-5M4 17v-5h5M6 8a7 7 0 0 1 11-2l3 5M4 13l3 5a7 7 0 0 0 11-2",
    refresh:"M20 8v5h-5m4-1a7.5 7.5 0 1 0-2 5",plus:"M12 5v14M5 12h14",close:"m6 6 12 12M18 6 6 18",
    folder:"M3 18V6a1 1 0 0 1 1-1h6l2 2h8a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1Z",
    layers:"m12 3 9 5-9 5-9-5 9-5Zm-9 9 9 5 9-5M3 16l9 5 9-5",back:"m13 5-7 7 7 7M6 12h14",
    undo:"M8 6 4 10l4 4m-4-4h10a4 4 0 0 1 0 8h-4",redo:"m16 6 4 4-4 4m4-4H10a4 4 0 0 0 0 8h4",
    more:"M4 12h.1m7.9 0h.1m7.9 0h.1",brush:"m13 6 4-4 4 4-9 9-4-4 5-5ZM8 11c-5-1-5 4-7 8 4-1 8 1 10-4",
    eraser:"m7 18-4-4a2 2 0 0 1 0-3l8-8a2 2 0 0 1 3 0l6 6a2 2 0 0 1 0 3l-7 7H9a3 3 0 0 1-2-1Zm0-10 9 9m-3 2h9",
    tools:"M4 7h16M4 12h16M4 17h16M8 5v4m7 1v4m-5 1v4",eye:"M2 12s4-6 10-6 10 6 10 6-4 6-10 6S2 12 2 12Zm10-2a2 2 0 1 0 0 4 2 2 0 0 0 0-4Z",
    hidden:"M2 12s4-6 10-6 10 6 10 6-4 6-10 6S2 12 2 12ZM4 4l16 16",
    controls:"M4 7h16M4 17h16M9 4v6m6 4v6",focus:"M4 9V4h5m6 0h5v5M4 15v5h5m6 0h5v-5",
    star:"m12 3 2.7 5.5 6.1.9-4.4 4.3 1 6.1-5.4-2.9-5.4 2.9 1-6.1-4.4-4.3 6.1-.9L12 3Z",
    film:"M3 5h18v14H3ZM7 5v14m10-14v14M3 10h4m-4 4h4m10-4h4m-4 4h4",play:"m9 5 11 7-11 7Z",stop:"M7 7h10v10H7Z",
    grip:"M8 6h.1m7.9 0h.1M8 12h.1m7.9 0h.1M8 18h.1m7.9 0h.1",
    search:"M20 20l-4.4-4.4M17 10.5a6.5 6.5 0 1 1-13 0 6.5 6.5 0 0 1 13 0Z",
    portrait:"M7 3h10v18H7Z",square:"M5 5h14v14H5Z",landscape:"M3 7h18v10H3Z",
    fit:"M4 8V4h4m8 0h4v4m0 8v4h-4m-8 0H4v-4m4-8h8v8H8Z",
    strokes:"M4 15c4-6 5 5 9-1s5 1 7-4M4 9c4-6 5 5 9-1s5 1 7-4M4 21c4-6 5 5 9-1s5 1 7-4",
    effects:"m12 3 1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8L12 3Zm6 14v5m-2.5-2.5h5M5 15v4m-2-2h4"
};
function icon(el,name) {
    const svg=document.createElementNS("http://www.w3.org/2000/svg","svg"),path=document.createElementNS(svg.namespaceURI,"path");
    svg.setAttribute("viewBox","0 0 24 24");svg.setAttribute("aria-hidden","true");
    for(const [k,v] of Object.entries({d:paths[name],fill:"none",stroke:"currentColor","stroke-width":name==="more"?"3":"1.65",
        "stroke-linecap":"round","stroke-linejoin":"round"}))path.setAttribute(k,v);
    svg.append(path);el.append(svg);
}
document.querySelectorAll("[data-icon]").forEach(el=>icon(el,el.dataset.icon));
const queries=new Map(), partSize=48*1024;
window.raintReply=(id,result)=>{
    const handlers=queries.get(id);
    if(!handlers)return;
    queries.delete(id);
    if(result.error)handlers.reject(new Error(result.error));else handlers.resolve(result);
};
async function call(action,args={},blob) {
    if(!window.RaintNative) throw new Error("Open the Raint Android app to connect.");
    const id=uuid();
    try {
        if(blob) {
            if(blob.size>MAX||!RaintNative.begin(id))throw new Error("Could not prepare the painting for transfer.");
            for(let start=0;start<blob.size;start+=partSize) {
                const data=new Uint8Array(await blob.slice(start,start+partSize).arrayBuffer());
                let bin="";
                for(let a=0;a<data.length;a+=8192)bin+=String.fromCharCode(...data.subarray(a,a+8192));
                if(!RaintNative.append(id,btoa(bin)))throw new Error("Painting upload is too large.");
            }
        }
        const reply=await new Promise((resolve,reject)=>{
            queries.set(id,{resolve,reject});
            RaintNative.call(id,JSON.stringify({action,...args}));
        });
        if(reply.size!=null) {
            if(reply.size<0||reply.size>MAX)throw new Error("Painting exceeds the phone limit.");
            const chunks=[];
            for(let i=0;i*partSize<reply.size;i++)chunks.push(Uint8Array.from(atob(RaintNative.chunk(id,i)),c=>c.charCodeAt(0)));
            reply.blob=new Blob(chunks,{type:"application/octet-stream"});
            if(reply.blob.size!==reply.size)throw new Error("Painting download was interrupted.");
        }
        if(reply.json!=null)reply.data=JSON.parse(reply.json);
        return reply;
    } finally {RaintNative.clear(id);}
}
const db=new Promise((resolve,reject)=>{
    const req=indexedDB.open("raint-paintings",1);
    req.onupgradeneeded=()=>req.result.createObjectStore("gallery",{keyPath:"id"});
    req.onsuccess=()=>resolve(req.result);
    req.onerror=()=>reject(req.error);
});
async function storage(mode,fn) {
    const conn=await db;
    return new Promise((resolve,reject)=>{
        const txn=conn.transaction("gallery",mode),result=fn(txn.objectStore("gallery"));
        txn.oncomplete=()=>resolve(result.result);
        txn.onerror=txn.onabort=()=>reject(txn.error??new Error("Could not save to your phone."));
    });
}
const all=()=>storage("readonly",o=>o.getAll()), local=id=>storage("readonly",o=>o.get(id)), keep=row=>storage("readwrite",o=>o.put(row));
const forget=id=>storage("readwrite",o=>o.delete(id));
let current=null,peer=null,online=false,remote=new Map(),writing=Promise.resolve(),refreshJob,syncJob,changeTimer,syncTimer,toastTimer,opening=false;
let galleryEditing=false;
function readPrefs() {
    try {return JSON.parse(localStorage.getItem("studio-preferences"))??{};}
    catch {return {};}
}
const prefs={stabilize:.26,pressureAmount:.82,fillTolerance:20,penOnly:false,tapShortcuts:true,rotateGestures:true,favorites:[],custom:[],colors:[],...readPrefs()};
const savePrefs=()=>localStorage.setItem("studio-preferences",JSON.stringify(prefs));
const painter=new Painter($("view"),changed,notice);
for(const key of ["stabilize","pressureAmount","fillTolerance","penOnly","tapShortcuts","rotateGestures"])painter[key]=prefs[key];
painter.picked=c=>{setColor(c);setTool("brush");};

function notice(text) {
    const target=$("panel").open?$("panel-feedback"):$("toast");
    target.textContent=text;target.hidden=false;
    clearTimeout(toastTimer);
    toastTimer=setTimeout(()=>target.hidden=true,4200);
}
function queueWrite(action) {
    const result=writing.then(action);
    writing=result.catch(()=>{});
    return result;
}
function status() {
    if(!current)return;
    const {version,saved,row,project}=current;
    $("doc-name").textContent=project.title;
    const state=version!==saved?"Saving…":row.pending?(online?"Sync pending":"Saved locally"):row.peer?"Saved on phone and PC":"Saved locally";
    const label=$("doc-status");
    const text=painter.maskLayer?"Editing layer mask":state;
    if(label.textContent!==text)label.textContent=text;
    label.classList.toggle("quiet-status",!painter.maskLayer&&version===saved&&!row.pending);
    $("doc-name").title=`${project.title} · ${text}`;
    $("undo").disabled=!painter.undo.length;$("redo").disabled=!painter.redo.length;
}
function setOnline(flag) {
    online=flag;
    $("pair").classList.toggle("connected",!!peer&&flag);
    $("pair").setAttribute("aria-label",phoneStatus());
    status();
}
function phoneStatus() {return !peer?"Phone sync":online?"Phone sync, PC connected":"Phone sync, PC offline";}
function changed() {
    if(!current)return;
    const doc=current;
    if(doc.animation)invalidateFrame(doc.project);
    doc.version++;status();clearTimeout(changeTimer);
    changeTimer=setTimeout(()=>save(doc).catch(e=>notice(e.message)),260);
}
function save(doc,force=false) {
    if(!doc)return Promise.resolve();
    return queueWrite(async()=>{
        if(!force&&doc.version===doc.saved)return;
        if(doc===current&&painter.stroke) {
            clearTimeout(changeTimer);changeTimer=setTimeout(()=>save(doc,force).catch(e=>notice(e.message)),500);return;
        }
        const project=snapshot(doc.project),version=doc.version;
        const animation=doc.animation&&animationSnapshot(doc.animation);
        const blob=animation?await writeAnimation(animation):await writePainting(project);
        const row={...doc.row,blob,title:animation?.title??project.title,kind:animation?"animation":"painting",
            thumb:drawScaled(animation?.frames[0].project??project,270,true).toDataURL(),updated:Date.now(),stamp:uuid(),pending:!!doc.row.peer};
        await keep(row);
        doc.row=row;doc.saved=version;status();
        if(row.peer&&row.peer===peer) {clearTimeout(syncTimer);syncTimer=setTimeout(()=>void syncAll(),1800);}
    });
}
function fileName(title,suffix="",animation=false) {
    const simple=title.replace(/[<>:"/\\|?*\u0000-\u001f]/g,"_").replace(/^[. ]+|[. ]+$/g,"");
    const stem=Array.from(simple||"Painting").slice(0,35).join("");
    return stem+"-"+(suffix?suffix+"-":"")+uuid().slice(0,8)+(animation?".raintanim":".raint");
}
function newRow(project,home=null,animation=false) {
    return {id:uuid(),file:home?fileName(project.title,"",animation):null,peer:home,revision:"",pending:!!home,title:project.title,
        kind:animation?"animation":"painting",updated:Date.now(),stamp:uuid()};
}
function showPainting(row,project,fresh=false,animation=null) {
    frameHistory.clear();
    current={row,project,animation,version:0,saved:fresh?-1:0};
    $("gallery").hidden=true;$("editor").hidden=false;
    setFocus(false);
    painter.load(project);renderTimeline();status();
}
async function back() {
    if(!current)return;
    stopAnimation();
    painter.cancel();clearTimeout(changeTimer);
    await save(current);
    current=null;frameHistory.clear();
    $("editor").hidden=true;$("gallery").hidden=false;
    await drawGallery();
    void refresh();
}
window.raintBack=()=>{
    if($("panel").open)close();
    else if($("editor").classList.contains("focus"))setFocus(false);
    else if(current)back().catch(e=>notice(e.message));
    else if(!$("search-box").hidden)toggleGallerySearch();
    else window.RaintNative?.leave();
};

function useRemote(reply) {
    if(reply.status!==200||!Array.isArray(reply.data))throw new Error("Could not read the PC gallery.");
    remote=new Map(reply.data.map(p=>[p.file,p]));
    if(peer&&(prefs.relay?.peer!==peer||prefs.relay.protocol!==reply.protocol)) {
        prefs.relay={peer,protocol:reply.protocol??1};savePrefs();
    }
    setOnline(true);
}
function canSyncAnimation(){return !!peer&&prefs.relay?.peer===peer&&prefs.relay.protocol>=2;}
function artworkTitle(artwork,title) {
    artwork.project.title=title;
    if(artwork.animation){artwork.animation.title=title;for(const frame of artwork.animation.frames)frame.project.title=title;}
}
function artworkRow(artwork,blob,ref={}) {
    return {...ref,kind:artwork.animation?"animation":"painting",title:artwork.project.title,blob,updated:Date.now(),stamp:uuid(),
        thumb:drawScaled(artwork.animation?.frames[0].project??artwork.project,270,true).toDataURL()};
}
function syncAll() {
    if(!peer||galleryEditing)return Promise.resolve();
    if(syncJob)return syncJob;
    const linked=peer;
    syncJob=(async()=>{
        try {
            const pending=(await all()).filter(row=>row.pending&&row.peer===linked);
            for(let row of pending) {
                if(linked!==peer)return;
                if(row.kind==="animation"&&!canSyncAnimation())continue;
                const send=r=>call("put",{file:r.file,revision:r.revision,peer:linked},r.blob);
                let answer=await send(row);
                if(linked!==peer)return;
                if(answer.status===410) {
                    await queueWrite(async()=>{
                        const latest=await local(row.id);
                        if(!latest||latest.file!==row.file||latest.peer!==linked)return;
                        const copy={...latest,file:null,peer:null,revision:"",pending:false};
                        await keep(copy);
                        if(current?.row.id===copy.id)current.row=copy;
                    });
                    remote.delete(row.file);
                    notice("Removed on PC. Your unsynced edits are saved on this phone.");
                    continue;
                }
                if(answer.status===409) {
                    const newest=await queueWrite(async()=>{
                        const recent=await local(row.id);
                        if(!recent||recent.peer!==linked)return null;
                        const source=await readArtwork(recent.blob);
                        const title=source.project.title+" (phone copy)";
                        artworkTitle(source,title);
                        const copy={...recent,file:fileName(recent.title,"phone",!!source.animation),title,stamp:uuid(),revision:"",
                            blob:source.animation?await writeAnimation(source.animation):await writePainting(source.project)};
                        await keep(copy);
                        if(current?.row.id===copy.id) {current.row=copy;artworkTitle(current,title);}
                        return copy;
                    });
                    if(!newest)continue;
                    row=newest;
                    notice("Both devices saved changes. Your phone edits were kept in a separate copy.");
                    answer=await send(row);
                    if(linked!==peer)return;
                }
                if(answer.status!==200||!answer.data?.revision)throw new Error("The PC could not save the painting.");
                setOnline(true);
                remote.set(row.file,answer.data);
                await queueWrite(async()=>{
                    const latest=await local(row.id);
                    if(!latest||latest.peer!==linked||latest.file!==row.file)return;
                    const merged={...latest,revision:answer.data.revision,pending:latest.stamp!==row.stamp};
                    await keep(merged);
                    if(current?.row.id===merged.id)current.row=merged;
                });
            }
        } catch(error) {
            if(linked===peer) {
                if(online)notice(error.message);
                setOnline(false);
            }
        } finally {
            syncJob=null;status();
        }
    })();
    return syncJob;
}

let followingOpen=false;
async function followOpenProject() {
    const doc=current,linked=peer;
    if(!doc||!linked||doc.row.peer!==linked||followingOpen||galleryEditing||document.hidden)return;
    followingOpen=true;
    try {
        if(doc.row.pending){await syncAll();return;}
        const {file,revision,stamp}=doc.row,version=doc.version;
        const safe=()=>current===doc&&peer===linked&&doc.row.file===file&&doc.row.stamp===stamp&&doc.version===version&&
            doc.version===doc.saved&&!doc.row.pending&&!document.hidden&&!$("panel").open&&!painter.playing&&!painter.pointers.size;
        if(!safe()||doc.removedFromPC)return;
        const check=await call("head",{file,peer:linked,revision});
        if(!safe())return;
        if(![200,304,404,405,410].includes(check.status))throw new Error("The PC did not reply to Phone Sync.");
        setOnline(true);
        if(check.status===304)return;
        if(check.status===410){doc.removedFromPC=true;notice("This project was removed on PC. Your open copy is still here.");return;}
        if(check.status===405) {
            const reply=await call("list",{peer:linked});
            if(!safe())return;
            useRemote(reply);
            if(!remote.has(file)||remote.get(file).revision===revision)return;
        } else if(check.status!==200||!check.revision||check.revision===revision)return;
        if(!safe())return;
        const response=await call("get",{file,peer:linked,revision});
        if(response.status!==200||!response.blob||!response.revision||!safe())return;
        const artwork=await readArtwork(response.blob);
        const row=artworkRow(artwork,response.blob,{...doc.row,revision:response.revision});
        await queueWrite(async()=>{
            if(!safe())return;
            const sameSize=artwork.project.width===doc.project.width&&artwork.project.height===doc.project.height;
            const view={x:painter.x,y:painter.y,zoom:painter.zoom,angle:painter.angle,mirror:painter.mirror};
            Object.assign(doc,artwork,{row});frameHistory.clear();
            painter.load(artwork.project);if(sameSize)Object.assign(painter,view);
            renderTimeline();painter.renderSoon();status();
            await keep(row);
            notice("Updated from PC");
        });
    } catch {if(linked===peer)setOnline(false);}
    finally {followingOpen=false;}
}
function refresh() {
    if(refreshJob)return refreshJob;
    if(galleryEditing)return Promise.resolve();
    const linked=peer;
    refreshJob=(async()=>{
        try {
            if(linked) {
                try {
                    const result=await call("list",{peer:linked});
                    if(linked!==peer)return;
                    useRemote(result);
                    await queueWrite(async()=>{
                        for(const row of await all()) {
                            if(linked!==peer)return;
                            if(row.peer!==linked||!row.revision||row.pending||remote.has(row.file)||current?.row.id===row.id)continue;
                            const removed=await call("get",{file:row.file,peer:linked});
                            if(removed.status===410)await forget(row.id);
                        }
                    });
                } catch {if(linked===peer)setOnline(false);}
                if(online)await syncAll();
            }
            if(!current)await drawGallery();
        } catch(e) {notice(e.message);}
        finally {refreshJob=null;}
    })();
    return refreshJob;
}
let galleryRenderKey;
async function drawGallery() {
    const rows=await all();
    if(current)return;
    const records=rows.map(row=>({row,pc:row.peer===peer&&row.file?remote.get(row.file):null}));
    const combined=new Set(records.map(r=>r.pc?.file).filter(Boolean));
    for(const pc of remote.values())if(!combined.has(pc.file))records.push({row:null,pc});
    records.sort((a,b)=>(b.row?.updated??Date.parse(b.pc.updated))-(a.row?.updated??Date.parse(a.pc.updated)));
    const query=$("gallery-search").value.trim().toLocaleLowerCase();
    const displayTitle=({row,pc})=>row?.pending?row.title:(pc?.title??row.title);
    const shown=records.filter(record=>displayTitle(record).toLocaleLowerCase().includes(query));
    const key=JSON.stringify([query,shown.map(({row,pc})=>[row?.id,row?.stamp,row?.updated,row?.pending,pc?.file,pc?.revision])]);
    if(key===galleryRenderKey)return;
    galleryRenderKey=key;
    const cards=$("cards");cards.replaceChildren();
    for(const {row,pc} of shown) {
        const title=displayTitle({row,pc}),card=galleryCard(row,pc,title),art=el("span","","thumb"),caption=el("span","","caption");
        if(row?.thumb) {const img=el("img");img.src=row.thumb;img.alt="";img.loading="lazy";img.decoding="async";art.append(img);}
        else icon(art,"layers");
        caption.append(el("strong",title));
        if(row?.kind==="animation"){
            const marker=el("i","","art-type");icon(marker,"film");art.append(marker);
            card.setAttribute("aria-label",title+", animation");
        }
        card.append(art,caption);cards.append(card);
    }
    $("empty").hidden=shown.length>0;
    $("empty").querySelector("h2").textContent=query?"No matching paintings":"No paintings yet";
}
function toggleGallerySearch() {
    const box=$("search-box"),search=$("gallery-search");
    box.hidden=!box.hidden;$("search-toggle").setAttribute("aria-expanded",String(!box.hidden));
    if(box.hidden){search.value="";void drawGallery().catch(error=>notice(error.message));}
    else search.focus();
}

function galleryCard(row,pc,title) {
    let down,timer,held=false;
    const card=btn("",()=>{if(!held&&!galleryEditing) return openRecord(row,pc);},"card");
    const cancel=()=>{clearTimeout(timer);down=null;};
    const actions=()=>{
        if(current||opening||galleryEditing||$("panel").open)return;
        held=true;
        cancel();
        const location=row?.pending?"Waiting to sync":row&&pc?"On phone and PC":row?"On this phone":"On PC";
        show(title,el("p",location),btn("Open",async()=>{close();await openRecord(row,pc);}),
            btn("Rename…",()=>renameGalleryPanel(row,pc,title)),btn("Delete…",()=>deleteGalleryPanel(row,pc,title)));
    };
    card.addEventListener("pointerdown",event=>{
        held=false;
        if(event.pointerType!=="touch"||!event.isPrimary)return;
        down={x:event.clientX,y:event.clientY};
        timer=setTimeout(actions,510);
    });
    card.addEventListener("pointermove",event=>{
        if(down&&Math.hypot(event.clientX-down.x,event.clientY-down.y)>11)cancel();
    });
    card.addEventListener("pointerup",cancel);
    card.addEventListener("pointercancel",cancel);
    card.addEventListener("contextmenu",event=>{event.preventDefault();actions();});
    return card;
}

async function editGalleryRecord(row,pc,edit) {
    if(galleryEditing||current||opening)return;
    galleryEditing=true;
    try {
        await refreshJob;
        await syncJob;
        await queueWrite(async()=>{
            if(row) {
                row=await local(row.id);
                if(!row)throw new Error("This painting has already been removed.");
            }
            const linked=row?.peer??(pc?peer:null),file=row?.file??pc?.file;
            let latest;
            if(linked) {
                if(linked!==peer)throw new Error("Reconnect to the PC for this painting first.");
                useRemote(await call("list",{peer:linked}));
                latest=remote.get(file);
            }
            await edit(row,latest,linked,file);
        });
        close();
        await drawGallery();
    } finally {galleryEditing=false;}
}

function renameGalleryPanel(row,pc,title) {
    const name=field("Name","text",title);
    name.input.maxLength=100;
    const apply=btn("Rename",async()=>{
        const next=name.input.value.trim();
        if(!next||/[\u0000-\u001f]/.test(next))throw new Error("Enter a valid painting name.");
        apply.disabled=true;
        try {
            await editGalleryRecord(row,pc,async(saved,latest,linked,file)=>{
                let blob=saved?.blob,rev=saved?.revision??"";
                if(!latest&&rev&&linked)throw new Error("This painting was removed from the PC.");
                if(latest&&(!blob||rev!==latest.revision)) {
                    if(saved?.pending)throw new Error("The PC has a newer save. Sync your edits before renaming.");
                    const got=await call("get",{file,peer:linked});
                    if(got.status!==200||!got.blob||!got.revision)throw new Error("Could not download the painting.");
                    blob=got.blob;rev=got.revision;
                }
                const entries=await unzipProject(blob);
                const header=entries.has("animation.json")?"animation.json":"manifest.json";
                const manifest=entries.get(header);
                if(!manifest||manifest.size>2_000_000)throw new Error("Invalid painting metadata.");
                const data=JSON.parse(decoder.decode(await manifest.read()));
                data[header==="animation.json"?"Title":"title"]=next;
                const files=new Map([...entries].map(([key,entry])=>[key,()=>entry.encoded]));
                files.set(header,encoder.encode(JSON.stringify(data)));
                blob=await zipProject(files);
                if(linked) {
                    const result=await call("put",{file,peer:linked,revision:rev},blob);
                    if(result.status!==200||!result.data?.revision)throw new Error("The PC could not rename the painting. Refresh and try again.");
                    remote.set(file,result.data);rev=result.data.revision;
                }
                if(saved)await keep({...saved,title:next,blob,revision:rev,pending:false,stamp:uuid(),updated:Date.now()});
            });
        } finally {apply.disabled=false;}
    },"accent");
    show("Rename painting",name.tile,apply,btn("Cancel",close));
}

function deleteGalleryPanel(row,pc,title) {
    const detail=pc||row?.peer?"This removes the painting from the phone and PC galleries.":"This removes the painting from this phone.";
    const remove=btn("Delete painting",async()=>{
        remove.disabled=true;
        try {
            await editGalleryRecord(row,pc,async(saved,latest,linked,file)=>{
                if(latest) {
                    const expected=pc?.revision||saved?.revision;
                    if(expected&&latest.revision!==expected)throw new Error("The PC painting changed. Refresh the gallery before deleting it.");
                    const result=await call("delete",{file,peer:linked,revision:latest.revision});
                    if(result.status===405)throw new Error("Update Raint on the PC to delete synced paintings from your phone.");
                    if(result.status!==204)throw new Error("The PC could not delete the painting. Refresh and try again.");
                    remote.delete(file);
                }
                if(saved)await forget(saved.id);
            });
        } finally {remove.disabled=false;}
    },"accent");
    show("Delete painting?",el("p",`“${title}” · ${detail}`),remove,btn("Cancel",close));
}
async function openRecord(row,pc) {
    if(opening||current)return;
    opening=true;
    try {
        let artwork;
        const linked=peer,file=pc?.file??(row?.peer===linked?row?.file:null);
        const v2=prefs.relay?.peer===linked&&prefs.relay?.protocol>=2;
        if(file&&linked&&(!row||online)&&!row?.pending&&(v2||!row||pc&&row.revision!==pc.revision)) {
            try {
                const got=await call("get",{file,peer:linked,revision:row?.revision??""});
                if(got.status!==304) {
                    if(got.status!==200||!got.blob||!got.revision||linked!==peer)throw new Error("Could not download the project.");
                    artwork=await readArtwork(got.blob);
                    row=artworkRow(artwork,got.blob,{id:row?.id??uuid(),file,peer:linked,revision:got.revision,pending:false});
                    await keep(row);
                }
            } catch(e) {
                if(!row)throw e;
                notice("Opened the last downloaded copy.");
            }
        }
        if(!row)throw new Error("Connect to your PC to download this painting.");
        artwork??=await readArtwork(row.blob);
        showPainting(row,artwork.project,false,artwork.animation);
    } finally {opening=false;}
}
function el(tag,text,classes) {
    const node=document.createElement(tag);
    if(text!=null)node.textContent=text;
    if(classes)node.className=classes;
    return node;
}
let lastTouchAction;
document.addEventListener("click",event=>{
    if(!lastTouchAction||event.detail===0||performance.now()-lastTouchAction.time>650||
        Math.hypot(event.clientX-lastTouchAction.x,event.clientY-lastTouchAction.y)>20)return;
    // A modal may close on pointerup before WebView sends its follow-up click to the surface below.
    event.preventDefault();
    event.stopImmediatePropagation();
},true);
function on(node,fn) {
    const run=()=>{
        try {Promise.resolve(fn()).catch(e=>notice(e.message));}catch(e){notice(e.message);}
    };
    let start;
    node.addEventListener("pointerdown",event=>{
        if(event.pointerType==="touch")start={id:event.pointerId,x:event.clientX,y:event.clientY};
    });
    node.addEventListener("pointercancel",()=>{start=null;});
    node.addEventListener("pointerup",event=>{
        const down=start;
        start=null;
        if(event.pointerType!=="touch"||!down||down.id!==event.pointerId||node.disabled||
            Math.hypot(event.clientX-down.x,event.clientY-down.y)>11)return;
        lastTouchAction={x:event.clientX,y:event.clientY,time:performance.now()};
        run();
    });
    node.addEventListener("click",run);
    return node;
}
const btn=(label,fn,classes)=>on(el("button",label,classes),fn);
function field(label,type,value) {
    const tile=el("label","","field"),input=el("input");
    input.type=type;input.value=value;tile.append(el("span",label),input);
    return {tile,input};
}
function check(label,value=false) {
    const tag=el("label","","check"),input=el("input");
    input.type="checkbox";input.checked=value;tag.append(el("span",label),input);
    return {tag,input};
}
function show(title,...items) {
    resetPanelStyles();
    $("panel-feedback").hidden=true;
    $("panel-title").textContent=title;
    $("panel-content").replaceChildren(...items);
    if(!$("panel").open)$("panel").showModal();
}
function resetPanelStyles() {
    const panel=$("panel");
    if(panel.classList.contains("effect-panel"))clearEffectPreview();
    if(panel.classList.contains("layer-panel")&&painter.effectPreview){
        painter.effectPreview=null;painter.cache.clear();painter.renderSoon();
    }
    panel.classList.remove("create-panel","layer-panel");
}
function close(){resetPanelStyles();$("panel").close();}
let pendingUpdate;
let updatesEnabled=false;
let updateProgress;
window.raintUpdateProgress=({received,total,rate})=>{
    if(!updateProgress)return;
    updateProgress.bar.value=received;
    updateProgress.bar.max=total;
    const megabytes=n=>(n/1048576).toFixed(1);
    const seconds=rate>0?Math.ceil((total-received)/rate):0;
    updateProgress.label.textContent=`${megabytes(received)} of ${megabytes(total)} MB · ${megabytes(rate)} MB/s${seconds>0?` · about ${seconds}s left`:""}`;
};
function updatePanel(release) {
    const status=el("p", ""), bar=el("progress"), notes=el("p",release.notes||""), actions=el("div","","row");
    const details=el("p",`Installed ${release.currentVersion} · ${(release.size/1048576).toFixed(1)} MB`);
    notes.style.whiteSpace="pre-wrap";
    bar.hidden=true;
    let verified=false;
    const action=btn("Download update", async()=>{
        action.disabled=true;
        try {
            if(!verified) {
                bar.hidden=false;
                status.textContent="Downloading…";
                updateProgress={bar,label:status};
                await call("updateDownload");
                verified=true;
                action.textContent="Install update";
                status.textContent="Verified. Install when you are ready.";
            } else {
                const result=await call("updateInstall");
                if(result.permission) status.textContent="Allow Raint to install the update in Android settings, then return and tap Install update.";
            }
        } catch(e) {
            status.textContent=e.message;
            verified=false;
            action.textContent="Retry download";
        } finally {updateProgress=null;action.disabled=false;}
    },"accent");
    actions.append(action,btn("Later",close));
    show(`Raint ${release.version} is available`,details,notes,bar,status,actions);
}
async function checkForUpdate() {
    if(pendingUpdate) {updatePanel(pendingUpdate);return;}
    const update=await call("updateCheck");
    if(update.available){pendingUpdate=update;$("update-dot").hidden=false;updatePanel(update);}
    else notice("Raint is up to date.");
}
function galleryMenu() {
    const actions=[btn("Refresh gallery",async()=>{close();await refresh();})];
    if(updatesEnabled)actions.push(btn(pendingUpdate?"Update available":"Check for updates",checkForUpdate));
    show("Raint",...actions);
}
async function checkForUpdateInBackground() {
    try {
        updatesEnabled=(await call("updateStatus")).enabled;
        if(!updatesEnabled)return;
        const result=await call("updateCheck");
        if(result.available){pendingUpdate=result;$("update-dot").hidden=false;}
    } catch { }
}
function newPanel() {
    let animation=false,transparent=false;
    const modes=el("div","","canvas-modes"),sizes=el("div","","canvas-presets"),dimensions=el("div","","canvas-dimensions");
    const backgrounds=el("div","","canvas-backgrounds"),paper=btn("",()=>selectBackground(false),"paper-swatch"),clear=btn("",()=>selectBackground(true),"paper-swatch transparent");
    const w=el("input"),h=el("input"),title=field("Name","text",""),fps=field("Frames per second","number",12),dpi=field("Print resolution (DPI)","number",96);
    function dimension(input,label,value){
        input.type="number";input.inputMode="numeric";input.min=1;input.max=4096;input.value=value;input.setAttribute("aria-label",label);
    }
    dimension(w,"Width in pixels",1600);dimension(h,"Height in pixels",2000);
    dimensions.append(w,el("span","×"),h,el("span","px"));
    title.input.maxLength=100;title.input.placeholder="Untitled";
    paper.setAttribute("aria-label","Paper background");clear.setAttribute("aria-label","Transparent background");
    backgrounds.append(el("span","Background"),paper,clear);
    function selectBackground(value){
        transparent=value;paper.setAttribute("aria-pressed",String(!value));clear.setAttribute("aria-pressed",String(value));
    }
    selectBackground(false);
    const presets=[["Portrait",1600,2000,"portrait"],["Square",2048,2048,"square"],["Landscape",2000,1400,"landscape"]];
    function highlightSize(){
        [...sizes.children].forEach((button,i)=>button.setAttribute("aria-pressed",String(Number(w.value)===presets[i][1]&&Number(h.value)===presets[i][2])));
    }
    for(const [label,x,y,symbol] of presets){
        const button=btn("",()=>{w.value=x;h.value=y;highlightSize();});
        const mark=el("i");icon(mark,symbol);button.append(mark,el("span",label));sizes.append(button);
    }
    highlightSize();w.addEventListener("input",highlightSize);h.addEventListener("input",highlightSize);
    const advanced=el("details","","canvas-advanced");
    advanced.append(el("summary","Advanced"),title.tile,dpi.tile);
    const create=btn("Create canvas",async()=>{
        const x=Number(w.value),y=Number(h.value);
        if(![x,y].every(n=>Number.isInteger(n)&&n>=1&&n<=4096))throw new Error("Use dimensions between 1 and 4,096 pixels.");
        const resolution=Number(dpi.input.value),rate=Number(fps.input.value);
        if(!Number.isInteger(resolution)||resolution<1||resolution>1200)throw new Error("Use a resolution from 1 to 1,200 DPI.");
        if(animation&&(!Number.isInteger(rate)||rate<1||rate>60))throw new Error("Use a frame rate from 1 to 60.");
        create.disabled=true;
        const p=newPainting(title.input.value.trim()||title.input.placeholder,x,y,transparent);
        p.dpi=resolution;
        const clip=animation?{title:p.title,fps:rate,loop:true,index:0,frames:[frameOf(p)]}:null;
        showPainting(newRow(p,animation&&!canSyncAnimation()?null:peer,animation),p,true,clip);close();
        await save(current);
    },"accent");
    const paintingMode=btn("Painting",()=>selectMode(false)),animationMode=btn("Animation",()=>selectMode(true));
    modes.append(paintingMode,animationMode);
    function selectMode(value){
        animation=value;
        paintingMode.setAttribute("aria-pressed",String(!value));animationMode.setAttribute("aria-pressed",String(value));
        fps.tile.hidden=!value;title.input.placeholder=value?"Untitled animation":"Untitled";
        create.textContent=value?"Create animation":"Create canvas";
    }
    selectMode(false);
    const footer=el("div","","canvas-create");footer.append(create);
    show("New canvas",modes,sizes,dimensions,backgrounds,fps.tile,advanced,footer);
    $("panel").classList.add("create-panel");
}
async function importFile() {
    if(opening)return;
    opening=true;
    try {
        const response=await call("import");
        if(response.blob) {
            const {project,animation}=await readArtwork(response.blob);
            showPainting(newRow(project),project,true,animation);await save(current);
        }
    } finally {opening=false;}
}
function pairPanel() {
    const note=el("p","On Windows, open File → Phone sync → Pair phone with QR code."),input=el("textarea");
    input.rows=3;input.spellcheck=false;input.autocapitalize="off";input.placeholder="Pairing code";input.setAttribute("aria-label","Pairing code");
    const connect=async code=>{
        if(syncJob)throw new Error("Wait for the current transfer to finish.");
        if(!code.trim())throw new Error("Paste the pairing code from your PC.");
        const response=await call("pair",{code:code.trim()});
        if(response.status!==200||!response.peer)throw new Error("The PC rejected the pairing code.");
        peer=response.peer;useRemote(response);close();
        await drawGallery();void refresh();
    };
    const control=async work=>{
        scan.disabled=pair.disabled=true;
        try {
            await work();
        } finally {scan.disabled=pair.disabled=false;}
    };
    const scan=btn("Scan PC code",()=>control(async()=>{
        if(syncJob)throw new Error("Wait for the current transfer to finish.");
        const result=await call("scan");
        if(result.code)await connect(result.code);
    }),"accent");
    const pair=btn(peer?"Update using a code":"Pair with pasted code",()=>control(()=>connect(input.value)));
    const items=[el("p",phoneStatus()),note,scan,input,pair];
    if(peer)items.push(btn("Refresh synced paintings",async()=>{close();await refresh();}));
    if(peer)items.push(btn("Disconnect from PC",async()=>{
        if(syncJob)throw new Error("Wait for the current transfer to finish.");
        await call("disconnect");peer=null;remote.clear();setOnline(false);close();await drawGallery();
    }));
    show("Phone sync",...items);
}
function setColor(color) {
    if(!/^#[a-f\d]{6}$/i.test(color))throw new Error("Use a six-digit hex color.");
    painter.color=color.toLowerCase();$("color-swatch").style.background=color;
}
function rememberColor(color) {
    setColor(color);
    prefs.colors=[painter.color,...prefs.colors.filter(c=>c!==painter.color)].slice(0,12);
    savePrefs();
}
const inkSettings={brush:{size:14,opacity:100},eraser:{size:24,opacity:100}};
let inkTool="brush";
function setTool(tool) {
    painter.cancel();
    const previous=painter.tool;
    painter.tool=tool;
    if(Object.hasOwn(inkSettings,tool)){
        inkTool=tool;
        if(tool!==previous){
            $("size").value=inkSettings[tool].size;$("opacity").value=inkSettings[tool].opacity;sliders();
        }
    }
    const erasing=inkTool==="eraser",ink=$("ink-toggle"),symbol=$("ink-symbol");
    symbol.replaceChildren();icon(symbol,inkTool);$("ink-label").textContent=erasing?"Eraser":"Brush";
    ink.setAttribute("aria-pressed",String(tool===inkTool));
    ink.setAttribute("aria-label",tool===inkTool?(erasing?"Switch to brush":"Switch to eraser"):(erasing?"Use eraser":"Use brush"));
    $("tools").setAttribute("aria-pressed",String(!Object.hasOwn(inkSettings,tool)));
}
function toggleInk(){setTool(painter.tool===inkTool?(inkTool==="brush"?"eraser":"brush"):inkTool);}
function brushPreview(b) {
    const canvas=raster(101,26);
    canvas.className="brush-preview";
    const tip=painter.tip(b,"#ecdae4");
    const ctx=canvas.getContext("2d");
    for(let x=7;x<94;x+=2.2) {
        const f=(x-7)/87,d=3+17*Math.sin(f*Math.PI);
        const h=d*b.roundness;
        ctx.globalAlpha=b.flow;
        ctx.drawImage(tip,x-d/2,13+3*Math.sin(f*Math.PI*2)-h/2,d,h);
    }
    return canvas;
}
function brushPanel(family="All") {
    const category=el("select"),search=el("input"),top=el("div","","row"),list=el("div","","brush-list");
    for(const item of ["All","Favorites","My brushes",...brushFamilies]) {
        const option=el("option",item);option.value=item;category.append(option);
    }
    category.value=family;category.setAttribute("aria-label","Brush category");
    search.type="search";search.placeholder="Search brushes";search.setAttribute("aria-label","Search brushes");
    top.append(category,search);
    function rows() {
        const value=search.value.trim().toLowerCase();
        list.replaceChildren();
        for(const b of [...brushes,...prefs.custom]) {
            const group=category.value,favorite=prefs.favorites.includes(b.id);
            if(group!=="All"&&!(group==="Favorites"&&favorite)&&!(group==="My brushes"&&b.custom)&&group!==b.family)continue;
            if(value&&!b.name.toLowerCase().includes(value))continue;
            const row=el("div","","brush-row");
            const item=btn("",()=>{
                painter.brush=b;setTool("brush");$("size").value=b.size;sliders();close();
            },"list-btn "+(painter.brush.id===b.id?"selected":""));
            const words=el("span","","brush-name");
            words.append(el("strong",b.name),el("small",b.custom?"Custom":b.family));
            item.append(brushPreview(b),words);
            const star=btn("",()=>{
                prefs.favorites=favorite?prefs.favorites.filter(id=>id!==b.id):[...prefs.favorites,b.id];
                savePrefs();rows();
            },"compact quiet "+(favorite?"liked":""));
            star.setAttribute("aria-label",(favorite?"Unfavorite ":"Favorite ")+b.name);icon(star,"star");
            row.append(item,star);list.append(row);
        }
        if(!list.children.length)list.append(el("p","No brushes match."));
    }
    category.addEventListener("change",rows);search.addEventListener("input",rows);rows();
    const commands=el("div","","row brush-actions");
    commands.append(btn("Brush settings",()=>brushEditor(painter.brush)),btn("Import preset",importMobileBrush));
    show("Brush library",top,commands,list);
}
async function importMobileBrush() {
    const response=await call("import");
    if(!response.blob)return;
    if(response.blob.size>16384)throw new Error("This brush preset is too large.");
    let data;
    try{data=JSON.parse(await response.blob.text());}catch{throw new Error("Choose a Raint mobile brush preset.");}
    const brush=mobileBrushData(data);
    if(prefs.custom.length>=80)throw new Error("The custom brush library has reached 80 presets.");
    prefs.custom.push(brush);savePrefs();brushPanel("My brushes");
}
async function exportMobileBrush(brush,name) {
    const preset={format:"raint-mobile-brush",version:1,brush:{...brush,name:name.trim()}};
    mobileBrushData(preset);
    const blob=new Blob([JSON.stringify(preset)],{type:"application/json"});
    const title=preset.brush.name.replace(/[<>:"/\\|?*]/g,"_");
    if((await call("export",{name:title+".raintmobilebrush",type:"application/octet-stream"},blob)).status===200)notice("Brush preset saved");
}
function toolsPanel() {
    const grid=el("div","","tool-grid");
    const items=[["brush","Brush library","brush"],["eraser","Eraser","eraser"],["smudge","Smudge","brush"],
        ["eyedropper","Eyedropper","controls"],["fill","Bucket fill","color"],["pan","Pan canvas","focus"]];
    for(const [id,label,symbol] of items) {
        const b=btn(label,()=>{if(id==="brush")brushPanel();else{setTool(id);close();}},painter.tool===id?"selected":"");
        if(paths[symbol])icon(b,symbol);grid.append(b);
    }
    show("Tools",grid,btn("Selections and transform",selectionPanel,"list-btn"));
}
function sliderField(label,min,max,value,change) {
    const labelNode=el("label","","field slider-field"),title=el("span","","inline"),indicator=el("output",String(value));
    const input=el("input");
    input.type="range";input.min=min;input.max=max;input.value=value;
    title.append(el("span",label),indicator);
    labelNode.append(title,input);
    input.addEventListener("input",()=>{indicator.value=input.value;change(Number(input.value));});
    return labelNode;
}
function brushEditor(brush) {
    const working={speed:0,taper:0,pressureFlow:1,mix:0,...brush},name=field("Brush name","text",brush.custom?brush.name:brush.name+" Custom");
    name.input.maxLength=36;
    const preview=raster(424,128);
    preview.className="scratch-strip";
    function paintExample() {
        const ctx=preview.getContext("2d");
        ctx.clearRect(0,0,preview.width,preview.height);
        const tip=painter.tip(working,"#f1b2c2");
        for(let i=16;i<406;i+=Math.max(.8,working.size*working.spacing/2)) {
            const t=(i-16)/390,pressure=lerp(1,.24+Math.sin(t*Math.PI)*.76,Math.max(.38,working.speed));
            const start=working.taper?lerp(.15,1,cap((i-16)/Math.max(1,working.size*working.taper))**.55):1;
            const r=cap(working.size/125)*33*pressure*start+1;
            ctx.save();ctx.translate(i,65+Math.sin(t*Math.PI*2)*19);ctx.rotate(working.angle*Math.PI/180);
            ctx.globalAlpha=working.flow*lerp(1,pressure,working.pressureFlow);ctx.drawImage(tip,-r,-r*working.roundness,2*r,2*r*working.roundness);ctx.restore();
        }
    }
    const settings=brushControls.map(([title,lo,hi,key,scale])=>sliderField(title,lo,hi,Math.round(working[key]*scale),n=>{working[key]=n/scale;paintExample();}));
    paintExample();
    const buttons=el("div","","row");
    buttons.append(btn("Library",()=>brushPanel()),btn(brush.custom?"Save brush":"Save as custom",()=>{
        if(!name.input.value.trim())throw new Error("Enter a brush name.");
        working.name=name.input.value.trim();
        working.custom=true;
        if(!brush.custom) {
            if(prefs.custom.length>=80)throw new Error("The custom brush library has reached 80 presets.");
            working.id=uuid();prefs.custom.push(working);
        } else prefs.custom=prefs.custom.map(b=>b.id===working.id?working:b);
        painter.brush=working;
        setTool("brush");$("size").value=working.size;sliders();savePrefs();brushPanel("My brushes");
    },"accent"));
    show("Brush settings",name.tile,preview,...settings,buttons,btn("Export preset",()=>exportMobileBrush(working,name.input.value)));
}
function toHsv(hex) {
    const n=Number.parseInt(hex.slice(1),16),r=(n>>>16)/255,g=((n>>>8)&255)/255,b=(n&255)/255;
    const high=Math.max(r,g,b),low=Math.min(r,g,b),d=high-low;
    const h=!d?0:high===r?(g-b)/d:high===g?2+(b-r)/d:4+(r-g)/d;
    return {h:(h*60+360)%360,s:high?d/high:0,v:high};
}
function fromHsv({h,s,v}) {
    const fn=n=>{
        const k=(n+h/60)%6;
        return Math.round(255*(v-v*s*Math.max(0,Math.min(k,4-k,1)))).toString(16).padStart(2,"0");
    };
    return "#"+fn(5)+fn(3)+fn(1);
}
function colors() {
    const hsv=toHsv(painter.color),hex=field("Hex color","text",painter.color),palette=el("div","","palette"),recent=el("div","","palette");
    const pad=el("div","","color-pad"),pin=el("span"),bar=el("input","","hue");
    pad.append(pin);pad.setAttribute("aria-label","Saturation and value");
    const value=()=>{
        pad.style.backgroundColor=fromHsv({...hsv,s:1,v:1});
        pin.style.left=hsv.s*100+"%";pin.style.top=(1-hsv.v)*100+"%";
        bar.value=Math.round(hsv.h);
        setColor(fromHsv(hsv));hex.input.value=painter.color;
    };
    const choose=c=>{Object.assign(hsv,toHsv(c));value();};
    const pointer=event=>{
        const rect=pad.getBoundingClientRect();
        hsv.s=cap((event.clientX-rect.left)/rect.width);hsv.v=1-cap((event.clientY-rect.top)/rect.height);value();
    };
    pad.addEventListener("pointerdown",event=>{pad.setPointerCapture(event.pointerId);pointer(event);});
    pad.addEventListener("pointermove",event=>{if(pad.hasPointerCapture(event.pointerId))pointer(event);});
    bar.type="range";bar.min=0;bar.max=359;bar.setAttribute("aria-label","Hue");
    bar.addEventListener("input",()=>{hsv.h=Number(bar.value);value();});
    hex.input.maxLength=7;
    hex.input.addEventListener("change",()=>{
        const color=hex.input.value.trim();
        if(/^#[a-f\d]{6}$/i.test(color))choose(color);
    });
    function chips(container,colors) {
        for(const c of colors) {
            const item=btn("",()=>choose(c),"chip");item.style.background=c;item.setAttribute("aria-label",c);container.append(item);
        }
    }
    chips(palette,["#0f0f13","#f1edf0","#420d20","#64182b","#87233d","#b91f42","#e53946","#c78d99",
        "#f4b396","#ab725b","#76628a","#44677d","#4e7563","#d7ad59"]);
    chips(recent,prefs.colors);
    value();
    show("Color",pad,bar,hex.tile,palette,...(prefs.colors.length?[el("small","Recently used"),recent]:[]),
        btn("Use color",()=>{rememberColor(hex.input.value.trim());close();},"accent"));
}
function setFocus(active) {
    $("editor").classList.toggle("focus",active);
    $("leave-focus").hidden=!active;
}
function workspace() {
    const pen=check("Stylus only",painter.penOnly),tap=check("Two-finger undo and three-finger redo",painter.tapShortcuts);
    const rotation=check("Twist to rotate the canvas",painter.rotateGestures);
    const change=(key,v)=>{painter[key]=prefs[key]=v;savePrefs();};
    pen.input.addEventListener("change",()=>change("penOnly",pen.input.checked));
    tap.input.addEventListener("change",()=>change("tapShortcuts",tap.input.checked));
    rotation.input.addEventListener("change",()=>change("rotateGestures",rotation.input.checked));
    const guides=el("div","","row");
    for(const [label,id] of [["Guides off",null],["Center","center"],["Thirds","thirds"]])
        guides.append(btn(label,()=>{painter.guide=id;painter.renderSoon();workspace();},painter.guide===id?"selected":""));
    show("Workspace",sliderField("Stabilization",0,85,Math.round(painter.stabilize*100),n=>change("stabilize",n/100)),
        sliderField("Pressure response",0,100,Math.round(painter.pressureAmount*100),n=>change("pressureAmount",n/100)),
        sliderField("Bucket tolerance",0,100,painter.fillTolerance,n=>change("fillTolerance",n)),pen.tag,tap.tag,rotation.tag,guides,
        btn(painter.mirror?"Restore canvas view":"Mirror canvas view",()=>{painter.mirror=!painter.mirror;painter.renderSoon();close();}),
        btn("Canvas focus",()=>{close();setFocus(true);},"accent"));
}
function selectionPanel() {
    const modes=el("div","","tool-grid");
    for(const [label,key] of [["Rectangle","rectangle"],["Ellipse","ellipse"],["Freehand lasso","lasso"]])
        modes.append(btn(label,()=>{setTool(key);close();},painter.tool===key?"selected":""));
    const actions=el("div","","tool-grid"),apply=(label,key)=>btn(label,()=>{painter.transformRegion(key);close();});
    actions.append(apply("Flip horizontal","horizontal"),apply("Flip vertical","vertical"),apply("Rotate 90°","rotate"));
    const dx=field("Move X (px)","number",0),dy=field("Move Y (px)","number",0),row=el("div","","row");
    row.append(dx.tile,dy.tile);
    show("Selection and transform",modes,
        btn("Deselect",()=>{painter.selection=null;painter.renderSoon();if(["rectangle","ellipse","lasso"].includes(painter.tool))setTool("brush");close();}),
        actions,row,btn("Apply move",()=>{
            const x=Number(dx.input.value),y=Number(dy.input.value);
            if(![x,y].every(n=>Number.isFinite(n)&&Math.abs(n)<=8192))throw new Error("Enter an offset from −8,192 to 8,192 pixels.");
            if(x||y)painter.transformRegion("move",x,y);
            close();
        },"accent"));
}
let effectTimer;
function clearEffectPreview() {
    clearTimeout(effectTimer);
    $("panel").classList.remove("effect-panel");
    painter.effectPreview=null;painter.cache.clear();painter.renderSoon();
}
function effectsPanel() {
    painter.editableLayer();
    const effects=[
        ["blur","Gaussian blur",0,36,4,"Radius (px)"],["levels","Levels",0,110,18,"Clipping"],
        ["gamma","Midtones",25,240,125,"Gamma (%)"],["gradient","Gradient map",0,100,100,"Mix (%)"],
        ["brightness","Brightness",-100,100,20],["contrast","Contrast",-100,100,20],
        ["hue","Hue",-180,180,25],["saturation","Saturation",-100,100,20],
        ["posterize","Posterize",2,16,5,"Steps"],["gray","Grayscale",0,100,100],["invert","Invert",0,100,100]
    ];
    const options=el("div","","effect-choice"),settings=el("div","","effect-settings"),row=el("div","","row");
    const colors=[field("Shadows","color","#1a102b"),field("Midtones","color","#9b3154"),field("Highlights","color","#ffe4c9")];
    row.append(...colors.map(field=>field.tile));
    const copy=check("Apply to a layer copy",true),preview=check("Live preview",true);
    let choice,amount;
    const palette=()=>colors.map(field=>field.input.value);
    const update=()=>{
        clearTimeout(effectTimer);
        effectTimer=setTimeout(()=>{
            if(!$("panel").open||!$("panel").classList.contains("effect-panel"))return;
            painter.effectPreview=null;painter.cache.clear();
            try {
                if(preview.input.checked) {
                    const {layer,patches}=painter.calculateEffect(choice[0],amount,palette()),project=snapshot(current.project);
                    const target=project.layers.find(item=>item.id===layer.id);
                    for(const [key,,tile] of patches)target.paint.set(key,tile);
                    painter.effectPreview=project;
                }
                $("panel-feedback").hidden=true;
            } catch(error){notice(error.message);}
            painter.renderSoon();
        },115);
    };
    const select=(effect,index)=>{
        choice=effect;amount=effect[4];
        for(const [i,button] of [...options.children].entries())button.setAttribute("aria-pressed",String(i===index));
        row.hidden=effect[0]!=="gradient";
        settings.replaceChildren(sliderField(effect[5]??"Amount",effect[2],effect[3],amount,value=>{amount=value;update();}));
        update();
    };
    effects.forEach((effect,index)=>options.append(btn(effect[1],()=>select(effect,index))));
    for(const color of colors)color.input.addEventListener("input",update);
    preview.input.addEventListener("change",update);
    show("Layer effects",options,settings,row,preview.tag,copy.tag,btn("Apply",()=>{
        const [kind,label]=choice;
        if(!copy.input.checked){if(painter.applyEffect(kind,amount,palette()))close();else notice("This layer has no painted pixels.");return;}
        const {layer,patches}=painter.calculateEffect(kind,amount,palette());
        if(!patches.length){notice("This layer has no painted pixels.");return;}
        mutateLayers(project=>{
            const index=project.layers.indexOf(layer),duplicate=copyLayer(layer,layer.name+" · "+label);
            if(project.layers.length>=512)throw new Error("The painting is at its layer limit.");
            for(const [key,,tile] of patches)duplicate.paint.set(key,tile);
            project.layers.splice(index,1,{...layer,visible:false},duplicate);project.active=duplicate.id;
        });
        close();
    },"accent"));
    $("panel").classList.add("effect-panel");select(effects[0],0);
}
function mutateLayers(edit) {
    const p=current.project,before={layers:p.layers.slice(),active:p.active};
    edit(p);
    const after={layers:p.layers.slice(),active:p.active};
    painter.record(redo=>Object.assign(p,redo?after:before));
    painter.cache.clear();painter.renderSoon();
}
function replace(l,values) {mutateLayers(p=>{p.layers=p.layers.map(other=>other===l?{...l,...values}:other);});}
function copyLayer(l,name,id=uuid(),parent=l.parentId??null) {
    return {...l,id,name,parentId:parent,paint:new Map(l.paint),masks:new Map(l.masks)};
}
function layerDepth(p,l) {
    let depth=0;
    for(let parent=l.parentId;parent;parent=p.layers.find(item=>item.id===parent)?.parentId)depth++;
    return depth;
}
function branch(p,l) {
    const end=p.layers.indexOf(l)+1;
    let start=end-1;
    const depth=layerDepth(p,l);
    if(l.isGroup)while(start>0&&layerDepth(p,p.layers[start-1])>depth)start--;
    return [start,end];
}
function moveLayerBeside(source,target,above) {
    if(source===target||(source.parentId??null)!==(target.parentId??null))return;
    mutateLayers(project=>{
        const [start,end]=branch(project,source),entries=project.layers.splice(start,end-start);
        const [near,far]=branch(project,target);
        project.layers.splice(above?far:near,0,...entries);
    });
    layersPanel();
}

function layerDragHandle(project,source) {
    const handle=el("button","","layer-drag");
    icon(handle,"grip");handle.setAttribute("aria-label",`Reorder ${source.name}`);
    let drag,target,above;
    handle.addEventListener("pointerdown",event=>{
        if(event.button!==0||drag!=null)return;
        drag=event.pointerId;handle.setPointerCapture(drag);
    });
    function clear() {
        target?.classList.remove("drop-above","drop-below");target=null;
    }
    handle.addEventListener("pointermove",event=>{
        if(event.pointerId!==drag)return;
        clear();
        const row=document.elementFromPoint(event.clientX,event.clientY)?.closest("[data-layer]");
        const layer=project.layers.find(layer=>layer.id===row?.dataset.layer);
        if(!layer||layer===source||(layer.parentId??null)!==(source.parentId??null))return;
        const bounds=row.getBoundingClientRect();
        above=event.clientY<bounds.top+bounds.height/2;target=row;
        target.classList.add(above?"drop-above":"drop-below");
    });
    handle.addEventListener("pointerup",event=>{
        if(event.pointerId!==drag)return;
        const layer=project.layers.find(layer=>layer.id===target?.dataset.layer);
        const place=above;
        clear();drag=null;
        if(layer)moveLayerBeside(source,layer,place);
    });
    handle.addEventListener("lostpointercapture",()=>{clear();drag=null;});
    return handle;
}
function reorderLayer(step) {
    const p=current.project,l=activeLayer(p),siblings=p.layers.filter(item=>(item.parentId??null)===(l.parentId??null));
    const other=siblings[siblings.indexOf(l)+step];
    if(!other)return;
    mutateLayers(project=>{
        const [first,second]=step>0?[l,other]:[other,l];
        const [a,b]=branch(project,first),[c,d]=branch(project,second);
        project.layers.splice(a,d-a,...project.layers.slice(c,d),...project.layers.slice(b,c),...project.layers.slice(a,b));
    });
    layersPanel();
}
function clearMaskMode() {
    if(!painter.maskLayer)return;
    painter.maskLayer=null;
    if(painter.previousMaskColor)setColor(painter.previousMaskColor);
    status();
}
function duplicateLayer() {
    mutateLayers(p=>{
        const l=activeLayer(p),[start,end]=branch(p,l),items=p.layers.slice(start,end),ids=new Map(items.map(i=>[i.id,uuid()]));
        if(p.layers.length+items.length>512)throw new Error("The painting is at its layer limit.");
        const copies=items.map(i=>copyLayer(i,i===l?i.name+" copy":i.name,ids.get(i.id),ids.get(i.parentId)??i.parentId??null));
        p.layers.splice(end,0,...copies);p.active=copies.at(-1).id;
    });
    clearMaskMode();layersPanel();
}
function groupLayer() {
    mutateLayers(p=>{
        const l=activeLayer(p);
        if(l.isGroup||layerDepth(p,l)>=8||p.layers.length>=512)throw new Error("Select a layer that can be grouped.");
        const group=layer("Group");
        group.isGroup=true;group.parentId=l.parentId??null;
        p.layers.splice(p.layers.indexOf(l),1,{...l,parentId:group.id},group);p.active=group.id;
    });
    clearMaskMode();layersPanel();
}
function ungroupLayer() {
    mutateLayers(p=>{
        const l=activeLayer(p),index=p.layers.indexOf(l);
        if(!l.isGroup)return;
        p.layers=p.layers.filter(i=>i!==l).map(i=>i.parentId===l.id?{...i,parentId:l.parentId??null}:i);
        if(!p.layers.length)p.layers.push(layer("Layer 1"));
        p.active=p.layers[Math.min(Math.max(0,index-1),p.layers.length-1)].id;
    });
    clearMaskMode();layersPanel();
}
function removeLayer() {
    mutateLayers(p=>{
        const [a,b]=branch(p,activeLayer(p));
        p.layers.splice(a,b-a);
        if(!p.layers.length)p.layers.push(layer("Layer 1"));
        p.active=p.layers[Math.max(0,Math.min(a-1,p.layers.length-1))].id;
    });
    clearMaskMode();layersPanel();
}
function editMask() {
    const l=activeLayer(current.project);
    if(l.isGroup||l.text||l.locked)throw new Error("Select an unlocked paint layer to edit its mask.");
    if(painter.maskLayer===l.id)clearMaskMode();
    else {
        if(!l.mask)replace(l,{mask:true});
        painter.maskLayer=l.id;painter.previousMaskColor=painter.color;
        setColor("#000000");setTool("brush");
    }
    status();close();
}
function layerSettings() {
    const l=activeLayer(current.project),name=field("Layer name","text",l.name);
    const mode=el("label","","field"),select=el("select");
    for(const s of modes){const o=el("option",s);o.value=s;select.append(o);}
    select.value=l.blend;mode.append(el("span","Blend mode"),select);
    const lock=check("Lock layer",l.locked);
    const commands=el("div","","tool-grid");
    commands.append(btn("Duplicate",duplicateLayer),btn(l.isGroup?"Ungroup":"Group",l.isGroup?ungroupLayer:groupLayer),
        btn("Raise",()=>reorderLayer(1)),btn("Lower",()=>reorderLayer(-1)),btn("Delete layer",removeLayer));
    if(!l.isGroup&&!l.text)commands.append(btn(painter.maskLayer===l.id?"Paint pixels":l.mask?"Paint mask":"Add and paint mask",editMask));
    show("Layer settings",name.tile,mode,lock.tag,btn("Apply",()=>{
        replace(l,{name:name.input.value.trim()||"Layer",blend:select.value,locked:lock.input.checked});
        layersPanel();
    },"accent"),commands);
}
function layerThumb(l) {
    const canvas=raster(40,32);canvas.className="layer-thumb";
    const c=canvas.getContext("2d");
    if(!l.paint.size)return canvas;
    const entries=[...l.paint].slice(0,20),coords=entries.map(([key])=>key.split("_").map(Number));
    const x0=Math.min(...coords.map(a=>a[0])),y0=Math.min(...coords.map(a=>a[1]));
    const w=Math.max(...coords.map(a=>a[0]))-x0+1,h=Math.max(...coords.map(a=>a[1]))-y0+1;
    const size=Math.min(40/w,32/h);
    entries.forEach(([,tile],i)=>{
        c.drawImage(tileImage(tile),(coords[i][0]-x0)*size,(coords[i][1]-y0)*size,size,size);
    });
    return canvas;
}
function layersPanel() {
    const p=current.project,head=el("div","","row"),selected=activeLayer(p);
    head.append(btn("+ Paint layer",()=>{
        if(p.layers.length>=512)throw new Error("This painting is at its layer limit.");
        mutateLayers(project=>{
            const active=activeLayer(project),l=layer("Layer "+(project.layers.length+1));
            l.parentId=active.isGroup?active.id:active.parentId??null;
            const index=project.layers.indexOf(active)+(active.isGroup?0:1);
            project.layers.splice(index,0,l);project.active=l.id;
        });
        clearMaskMode();
        layersPanel();
    },"accent"),btn("Settings",layerSettings));
    const opacity=sliderField("Layer opacity",0,100,Math.round(selected.opacity*100/255),value=>{
        painter.effectPreview={...p,layers:p.layers.map(l=>l===selected?{...l,opacity:Math.round(value*255/100)}:l)};
        painter.cache.clear();painter.renderSoon();
    });
    const slider=opacity.querySelector("input");
    slider.addEventListener("change",()=>{
        const value=Math.round(Number(slider.value)*255/100);
        if(value!==selected.opacity)replace(selected,{opacity:value});
        layersPanel();
    });
    const toggles=el("div","","row layer-toggles");
    for(const [label,key] of [["Clipping","clip"],["Alpha lock","alphaLock"]]){
        const button=btn(label,()=>{replace(selected,{[key]:!selected[key]});layersPanel();});
        button.setAttribute("aria-pressed",String(!!selected[key]));
        button.disabled=key==="alphaLock"&&(selected.isGroup||!!selected.text);
        toggles.append(button);
    }
    const entries=[...p.layers].reverse().map(l=>{
        const row=el("div","","layer-row"),eye=btn("",()=>{replace(l,{visible:!l.visible});layersPanel();},"compact");
        row.dataset.layer=l.id;
        icon(eye,l.visible?"eye":"hidden");eye.setAttribute("aria-label",(l.visible?"Hide ":"Show ")+l.name);
        const select=btn("",()=>{if(painter.maskLayer!==l.id)clearMaskMode();p.active=l.id;status();layersPanel();},
            "layer-name "+(p.active===l.id?"selected":""));
        const description=el("span","","layer-details");
        description.append(el("strong",l.name));
        const detail=l.isGroup?"Group":l.text?"Text":l.mask?"Mask":l.blend!=="Normal"?l.blend:"";
        if(detail)description.append(el("small",detail));
        if(l.isGroup){const mark=el("i","","layer-thumb");icon(mark,"folder");select.append(mark);}
        else select.append(layerThumb(l));
        select.append(description);
        select.style.marginInlineStart=Math.min(layerDepth(p,l),4)*10+"px";
        row.append(eye,select,layerDragHandle(p,l));return row;
    });
    const list=el("div","","editor-layer-list");list.append(...entries);
    show("Layers",head,opacity,toggles,list);
    $("panel").classList.add("layer-panel");
}
async function exportFile(png) {
    const doc=current;
    stopAnimation();
    await save(doc);close();
    const {project,row}=doc;
    if(png&&project.width*project.height>20000000)throw new Error("Export this large canvas from Windows.");
    const blob=png?await new Promise((ok,fail)=>drawScaled(project,8192).toBlob(b=>b?ok(b):fail(new Error("PNG export failed.")))):row.blob;
    const clean=project.title.replace(/[<>:"/\\|?*\u0000-\u001f]/g,"_").slice(0,100)||"Painting";
    if((await call("export",{name:clean+(png?".png":doc.animation?".raintanim":".raint"),type:png?"image/png":"application/octet-stream"},blob)).status===200)notice("File saved");
}
function actions() {
    stopAnimation();
    const doc=current,f=field("Painting name","text",doc.project.title);
    const options=[f.tile,btn("Rename",()=>{
        doc.project.title=f.input.value.trim()||"Untitled";
        if(doc.animation){doc.animation.title=doc.project.title;for(const frame of doc.animation.frames)frame.project.title=doc.project.title;}
        changed();close();
    }),btn(doc.animation?"Save editable animation":"Save editable painting",()=>exportFile(false)),btn(doc.animation?"Export current frame PNG":"Export PNG",()=>exportFile(true))];
    if(doc.animation)options.push(btn("Export animated PNG",exportAnimation));
    if(peer)options.push(btn(doc.row.peer===peer?"Sync now":"Add to PC gallery",async()=>{
        if(doc.animation&&!canSyncAnimation()){
            useRemote(await call("list",{peer}));
            if(!canSyncAnimation())throw new Error("Update Raint on the PC to sync animations.");
        }
        if(doc.row.peer!==peer){doc.row={...doc.row,peer,file:fileName(doc.project.title,"",!!doc.animation),revision:""};await save(doc,true);}
        else await save(doc);
        close();await syncAll();notice(doc.row.pending?"Saved on phone. Sync will retry.":"Synced with PC");
    },"accent"));
    show("Painting actions",...options);
}
function sliders() {
    painter.size=Number($("size").value);painter.opacity=Number($("opacity").value)/100;
    if(Object.hasOwn(inkSettings,painter.tool))Object.assign(inkSettings[painter.tool],{size:painter.size,opacity:Number($("opacity").value)});
    $("size-label").value=painter.size+" px";$("opacity-label").value=$("opacity").value+"%";
}
for(const [id,fn] of Object.entries({pair:pairPanel,"gallery-menu":galleryMenu,"search-toggle":toggleGallerySearch,new:newPanel,open:importFile,back,undo:()=>painter.step(),redo:()=>painter.step(true),
    actions,options:workspace,"enter-focus":()=>setFocus(true),"leave-focus":()=>setFocus(false),fit:()=>painter.fit(),brush:()=>brushPanel(),"ink-toggle":toggleInk,
    tools:toolsPanel,effects:effectsPanel,color:colors,layers:layersPanel,dismiss:close}))on($(id),()=>{stopAnimation();return fn();});
bindTimeline();
$("panel").addEventListener("close",()=>{if(!$("panel").open)resetPanelStyles();});
let sizePreviewTimer;
$("size").addEventListener("input",()=>{
    stopAnimation();sliders();
    const ring=$("brush-size-preview");ring.hidden=false;
    ring.style.setProperty("--preview-size",clamp(painter.size*painter.zoom,5,155)+"px");
    clearTimeout(sizePreviewTimer);sizePreviewTimer=setTimeout(()=>ring.hidden=true,550);
});
$("opacity").addEventListener("input",()=>{stopAnimation();sliders();});
setColor(painter.color);setTool("brush");sliders();setOnline(false);
$("gallery-search").addEventListener("input",()=>drawGallery().catch(e=>notice(e.message)));
(async()=>{
    await drawGallery();
    if(window.RaintNative){
        setTimeout(checkForUpdateInBackground,1500);
        const initial=await call("status");
        if(!peer)peer=initial.peer??null;
        setOnline(online);
        await refresh();
    }
})().catch(e=>notice(e.message));
setInterval(()=>{
    if(document.hidden||!peer)return;
    if(!current)void refresh();
},12000);
setInterval(()=>{if(current)void followOpenProject();},4500);
document.addEventListener("visibilitychange",()=>{
    if(document.hidden&&current){stopAnimation();painter.cancel();save(current).catch(()=>{});}
    if(!document.hidden&&!current)void refresh();
    if(!document.hidden&&current)void followOpenProject();
});
