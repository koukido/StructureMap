import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const [projectFile, markdownFile, locale] = process.argv.slice(2);
const project = JSON.parse(readFileSync(projectFile, 'utf8').replace(/^\uFEFF/, ''));
const markdown = readFileSync(markdownFile, 'utf8');
const markers = [...markdown.matchAll(/^<a name="(sm-[a-z0-9-]+)"><\/a>$/gm)];
const sections = new Map(markers.map((anchor, i) =>
  [anchor[1], markdown.slice(anchor.index, markers[i + 1]?.index)]));
assert.equal(markers.length, sections.size, 'Duplicate anchor');
const checkLink = (from, to) => {
  assert(sections.has(from), `Missing section ${from}`);
  assert(sections.has(to), `Missing destination ${to}`);
  assert(sections.get(from).includes(`](#${to})`), `No link from ${from} to ${to}`);
};
const pageKey = index => `sm-p${String(index + 1).padStart(2,'0')}`;
const nodeKey = (pageIndex, nodeIndex) => `${pageKey(pageIndex)}-n${String(nodeIndex + 1).padStart(2,'0')}`;
const pageIndices = new Map(project.pages.map((page, i) => [page.id, i]));
const expectedAnchors = 1 + project.pages.length + project.pages.reduce((n, page) => n + page.nodes.length, 0);
assert.equal(sections.size, expectedAnchors, 'Export lost a page or node');

let children = 0;
project.pages.forEach((page, i) => {
  checkLink('sm-index', pageKey(i));
  checkLink(pageKey(i), 'sm-index');
  page.nodes.forEach((node, j) => {
    if (!node.childPageId) return;
    const child = pageKey(pageIndices.get(node.childPageId));
    checkLink(nodeKey(i,j), child);
    checkLink(child, nodeKey(i,j));
    children++;
  });
});
const edgeCount = project.pages.reduce((n,page) => n + page.edges.length, 0);
assert.equal([...markdown.matchAll(/^- P[0-9]+\.E[0-9]+：/gm)].length, edgeCount);
const backLabel = {'zh-CN':'返回图页树','ja-JP':'ページ階層に戻る','en-US':'Back to the page tree'}[locale];
assert(backLabel && markdown.includes(`[${backLabel}](#sm-index)`), 'Incorrect return link language');
console.log(`${locale}: ${project.pages.length} pages, ${children} parent/child pairs, ${edgeCount} original connections, ${sections.size} unique anchors.`);
