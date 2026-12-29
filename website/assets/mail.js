// Assembles the address in the browser so that it is not readable for simple harvesters.
document.querySelectorAll('a.mail').forEach(function (link) {
    var address = link.dataset.user + '@' + link.dataset.domain;
    link.href = 'mailto:' + address;
    link.textContent = address;
});
