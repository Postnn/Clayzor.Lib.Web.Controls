// ── Clay Grid — Print ───────────────────────────────────────────────────
//
// printHtml: renders a server-generated HTML string in a hidden iframe,
//            prints it, and cleans up after the dialog closes.
//
// Follows the same IIFE pattern as clayGridColumnDrag.js.

window.clayGridPrint = (function () {

    /**
     * Prints an HTML string in a hidden iframe. The iframe is created,
     * populated with the HTML, printed, and removed after the print dialog
     * closes. Returns a Promise so Blazor can await completion.
     *
     * @param {string} html — complete HTML document string
     * @returns {Promise<void>}
     */
    function printHtml(html) {
        return new Promise(function (resolve, reject) {
            var iframe = document.createElement('iframe');
            // Off-screen — never covers the visible grid, but still renders for print.
            iframe.style.cssText =
                'position:absolute;left:-9999px;top:0;width:800px;height:600px;';

            var printWindow;
            function cleanup() {
                if (printWindow) printWindow.removeEventListener('afterprint', afterPrint);
                iframe.remove();
            }
            function afterPrint() {
                cleanup();
                resolve();
            }

            try {
                document.body.appendChild(iframe);
                printWindow = iframe.contentWindow;
                if (!printWindow || typeof printWindow.print !== 'function') {
                    throw new Error('Печать недоступна в этом браузере.');
                }

                var doc = printWindow.document;
                doc.open();
                doc.write(html);
                doc.close();
                printWindow.addEventListener('afterprint', afterPrint, { once: true });
                printWindow.print();
            } catch (error) {
                cleanup();
                reject(error);
            }
        });
    }

    return {
        printHtml: printHtml
    };

})();
