"use strict";

const brushFamilies = ["Ink", "Graphite", "Paint", "Watercolor", "Airbrush", "Texture"];
const brushRows = [
    ["Dip Ink", "Ink", 14, .96, .08, 0, "round", 1, 1],
    ["Fine Liner", "Ink", 5, 1, .12, 0, "round", 1, 1],
    ["Felt Tip", "Ink", 18, .8, .13, .03, "round", .9, .9],
    ["Chisel Pen", "Ink", 23, .97, .12, 0, "chisel", 1, .4],
    ["Dry Ink", "Ink", 24, .9, .15, .55, "bristle", .8, .7],
    ["Broad Nib", "Ink", 32, .96, .13, .02, "chisel", .94, .34],
    ["Clean Marker", "Ink", 36, .83, .12, .05, "chisel", .64, .65],
    ["Soft Graphite", "Graphite", 17, .55, .16, .58, "round", .67, .78],
    ["Hard Pencil", "Graphite", 8, .82, .13, .4, "round", .7, .8],
    ["Draft Pencil", "Graphite", 12, .72, .16, .34, "round", .69, .86],
    ["Charcoal", "Graphite", 37, .51, .24, .77, "chalk", .65, .67],
    ["Powder Graphite", "Graphite", 45, .3, .25, .83, "chalk", .48, .76],
    ["Sanguine", "Graphite", 24, .55, .2, .61, "chalk", .67, .66],
    ["Round Paint", "Paint", 31, .8, .09, 0, "round", .95, 1],
    ["Filbert", "Paint", 35, .81, .12, .1, "round", .9, .56],
    ["Flat Bristle", "Paint", 44, .91, .17, .4, "bristle", .85, .53],
    ["Hog Bristle", "Paint", 47, .84, .21, .54, "bristle", .82, .62],
    ["Soft Glaze", "Paint", 69, .25, .12, .04, "round", .36, .88],
    ["Skin Halftone", "Paint", 42, .46, .12, .08, "round", .59, .94],
    ["Palette Knife", "Paint", 57, .96, .2, .19, "chisel", .96, .27],
    ["Round Wash", "Watercolor", 59, .19, .18, .35, "round", .32, .87],
    ["Granulating Wash", "Watercolor", 74, .26, .23, .61, "chalk", .3, .84],
    ["Dry Watercolor", "Watercolor", 34, .52, .24, .58, "bristle", .43, .78],
    ["Wet Edge", "Watercolor", 48, .19, .18, .25, "wash", .34, .9],
    ["Transparent Glaze", "Watercolor", 81, .13, .12, .16, "wash", .24, .96],
    ["Soft Airbrush", "Airbrush", 82, 0, .12, 0, "round", .31, 1],
    ["Detail Airbrush", "Airbrush", 26, .06, .1, 0, "round", .46, 1],
    ["Flat Mist", "Airbrush", 94, .02, .17, .06, "round", .29, .45],
    ["Fine Spray", "Airbrush", 61, .06, .19, .72, "spray", .36, 1],
    ["Wide Gradient", "Airbrush", 140, .03, .13, 0, "round", .28, 1],
    ["Linen Grain", "Texture", 74, .48, .23, .76, "weave", .49, .98],
    ["Pebble Grain", "Texture", 65, .46, .24, .67, "chalk", .57, .89],
    ["Hair Rake", "Texture", 31, .86, .14, .59, "bristle", .81, .44],
    ["Broken Stipple", "Texture", 64, .58, .28, .85, "spray", .74, 1],
    ["Powder Dust", "Texture", 67, .36, .31, .94, "spray", .47, .93],
    ["Crosshatch", "Texture", 59, .56, .25, .83, "weave", .51, .82],
    ["Silk Liner", "Ink", 10, .98, .06, 0, "round", 1, 1, .78, 2.4, .25],
    ["Soft Inker", "Ink", 19, .87, .07, .02, "round", .86, .95, .65, 1.5, .52],
    ["Split Nib", "Ink", 28, .93, .13, .62, "bristle", .89, .38, .5, 1.2, .4],
    ["Willow Pencil", "Graphite", 26, .37, .17, .85, "chalk", .42, .65, .2, 0, .75],
    ["Mechanical Pencil", "Graphite", 4, .98, .045, .15, "round", .83, 1, .1, 0, .83],
    ["Graphite Side", "Graphite", 78, .35, .23, .78, "chalk", .32, .32, .15, 0, .6],
    ["Velvet Gouache", "Paint", 42, .84, .085, .33, "bristle", .74, .86, .28, .6, .45],
    ["Opaque Round", "Paint", 40, .94, .06, .03, "round", .94, 1, .29, .7, .32],
    ["Scumble", "Paint", 92, .42, .22, .82, "chalk", .38, .7, .16, 0, .8],
    ["Shaded Wash", "Watercolor", 74, .28, .14, .4, "wash", .28, .94, .2, 0, .72],
    ["Dry Wash Edge", "Watercolor", 37, .52, .19, .67, "wash", .53, .77, .37, 1, .59],
    ["Paper Flecks", "Texture", 62, .47, .24, .86, "spray", .56, .83, .17, 0, .6],
    ["Wet Blender", "Paint", 48, .38, .12, .02, "round", .57, .85, .22, 0, .56, .82],
    ["Loaded Oil", "Paint", 46, .73, .11, .29, "bristle", .8, .58, .27, .45, .42, .42],
    ["Pigment Wash", "Watercolor", 72, .25, .14, .45, "wash", .33, .93, .24, .5, .65, .55]
];
const brushes = brushRows.map(([name,family,size,hardness,spacing,grain,shape,flow,roundness,speed=0,taper=0,pressureFlow=1,mix=0],index)=>
    ({id:"preset-"+index,name,family,size,hardness,spacing,grain,shape,flow,roundness,speed,taper,pressureFlow,mix,angle:shape==="chisel"?-30:0}));
const brushControls=[
    ["Size",1,300,"size",1],["Hardness",0,100,"hardness",100],["Flow",1,100,"flow",100],
    ["Spacing",2,60,"spacing",100],["Grain",0,100,"grain",100],["Roundness",10,100,"roundness",100],
    ["Angle",-180,180,"angle",1],["Finger speed response",0,100,"speed",100],
    ["Start taper",0,500,"taper",100],["Pressure to flow",0,100,"pressureFlow",100],["Wet mixing",0,100,"mix",100]
];

function mobileBrushData(data) {
    const brush=data?.brush;
    if(data?.format!=="raint-mobile-brush"||data.version!==1||!brush||typeof brush.name!=="string"||
        !brush.name.trim()||brush.name.length>36||/[\u0000-\u001f]/.test(brush.name)||
        !brushFamilies.includes(brush.family)||!["round","chisel","bristle","chalk","spray","wash","weave"].includes(brush.shape))
        throw new Error("Choose a Raint mobile brush preset.");
    const result={id:uuid(),name:brush.name.trim(),family:brush.family,shape:brush.shape,custom:true};
    for(const [,min,max,key,scale] of brushControls) {
        const value=brush[key];
        if(!Number.isFinite(value)||value<min/scale||value>max/scale)throw new Error("A brush setting is out of range.");
        result[key]=value;
    }
    return result;
}

const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
const cap = value => clamp(value, 0, 1);
const lerp = (a, b, factor) => a + (b - a) * factor;

function makeTip(brush, color) {
    const size=80, canvas=raster(size,size), ctx=canvas.getContext("2d"), img=new ImageData(size,size);
    const rgb=Number.parseInt(color.slice(1,7),16);
    const range=brush.hardness >= .96 ? .026 : Math.max(.055, 1-brush.hardness);
    for(let y=0;y<size;y++)for(let x=0;x<size;x++) {
        const nx=(x+.5-size/2)/(size/2-1), ny=(y+.5-size/2)/(size/2-1);
        const r=brush.shape==="chisel"?Math.max(Math.abs(nx)*.96,Math.abs(ny)) : Math.hypot(nx,ny);
        let a=cap((1-r)/range);
        if(brush.hardness<.45)a=Math.pow(a,1.22+(1-brush.hardness)*.65);
        if(a===0)continue;
        const noise=((Math.imul(x+201,1597334677)^Math.imul(y+15,2654435761))>>>0)/4294967295;
        if(brush.shape==="bristle") {
            const line=.25+.75*Math.pow((1+Math.sin((y+.15*x)*1.45))/2,.65);
            a*=lerp(1,line,brush.grain)*lerp(1,noise,brush.grain*.42);
        } else if(brush.shape==="weave") {
            const grain=.25+.75*Math.abs(Math.sin(x*.84)*Math.cos(y*.95));
            a*=lerp(1,grain,brush.grain)*lerp(1,noise,brush.grain*.42);
        } else if(brush.shape==="spray") {
            a*=noise>brush.grain*.85? .45+noise*.55:0;
        } else if(brush.shape==="wash") {
            a=cap(a*.74+Math.pow(Math.max(0,1-Math.abs(r-.72)*5),2)*.17)*lerp(1,noise,brush.grain*.7);
        } else {
            a*=lerp(1,Math.pow(noise,brush.shape==="chalk"?1.9:1.15),brush.grain);
        }
        const at=(y*size+x)*4;
        img.data[at]=rgb>>>16; img.data[at+1]=(rgb>>>8)&255; img.data[at+2]=rgb&255; img.data[at+3]=Math.round(a*255);
    }
    ctx.putImageData(img,0,0);
    return canvas;
}
