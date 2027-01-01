// 앱이 복사해 주는 Apps Script를 가짜 구글 환경에서 그대로 실행해 본다. 결과는 mock.py가 이어서 쓴다.
const fs = require('fs'), path = require('path'), vm = require('vm');

const file = name => path.join(process.env.WORK, name);
const today = new Date((process.argv[2] || '2027-01-01') + 'T00:00:00Z');
const due = n => new Date(today.getTime() + n * 864e5).toISOString();
const lists = [
  { id: 'L1', title: '내 할 일 목록', tasks: [{ title: '엄마 선물 고르기', due: due(0) }, { title: '헬스장 등록' }, { title: '' }, { title: '세금 신고서', due: due(3) }] },
  { id: 'L2', title: '긴 목록', tasks: Array.from({ length: 230 }, (_, i) => ({ title: '긴 목록 ' + i })) },
  { id: 'L3', title: '빈 목록' },
];

const google = {
  Tasks: {
    Tasklists: { list: () => ({ items: lists.map(({ id, title }) => ({ id, title })) }) },
    Tasks: {
      list(id, options) {
        if ('pageToken' in options && !options.pageToken) throw Error('빈 pageToken');
        if (options.showCompleted !== false || options.maxResults > 100) throw Error('옵션');
        const all = lists.find(l => l.id === id).tasks, start = +(options.pageToken || 0);
        if (!all) return {};
        return { items: all.slice(start, start + 100), nextPageToken: start + 100 < all.length ? String(start + 100) : undefined };
      },
    },
  },
  ContentService: { MimeType: { JSON: 'json' }, createTextOutput: text => ({ setMimeType: mime => ({ text, mime }) }) },
};
vm.createContext(google);
vm.runInContext(fs.readFileSync(file('script.gs'), 'utf8'), google);

const good = google.doGet({ parameter: { key: 'k1' } }), bad = google.doGet({ parameter: { key: 'x' } }), none = google.doGet();
fs.writeFileSync(file('tasks.json'), good.text);
fs.writeFileSync(file('tasks_bad.json'), bad.text);

const counts = JSON.parse(good.text).lists.map(l => l.items.length);
const ok = counts.join() === '3,230,0' && bad.text === '{"error":"key"}' && none.text === bad.text && good.mime === 'json';
console.log(ok ? '통과' : '실패', 'Apps Script', counts.join(', '));
process.exit(ok ? 0 : 1);
