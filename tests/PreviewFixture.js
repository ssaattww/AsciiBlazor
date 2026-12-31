// Browser-only tests supply original source partition data. The deployed app
// computes this in SourceRegions.Partition; the managed test checks parity with
// representative source regions.
import * as preview from '../src/AsciiBlazor/wwwroot/js/file-preview.js';
import { physicalUnits } from './SourceRegionFixture.js';
const units = source => physicalUnits(source.split(/\r\n|\r|\n/));
export * from '../src/AsciiBlazor/wwwroot/js/file-preview.js';
export function prepareDocument(source,visual=false,live=false,imagesDir='',context=null){
    return preview.prepareDocument(source,visual,live,imagesDir,context,live?units(source):null);
}
export function verifyVisual(plan){
    return preview.verifyVisual({...plan,units:plan.live?units(plan.source):null});
}
export function verifyTableRanges(plan){
    return preview.verifyTableRanges({...plan,units:plan.candidate===null?null:units(plan.candidate.replace(/^\uFEFF/,'')),
        ranges:plan.ranges.map(range=>({...range,units:units(range.raw)}))});
}
