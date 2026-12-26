export async function download(name, stream) {
    const url = URL.createObjectURL(new Blob([await stream.arrayBuffer()]));
    try {
        const link = document.createElement("a");
        link.href = url;
        link.download = name.split(/[\\/]/).pop() || "download";
        link.click();
    } finally {
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
}
