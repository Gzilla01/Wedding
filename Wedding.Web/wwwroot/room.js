window.weddingRoomPosition = (element, clientX, clientY) => {
    const { left, top, width, height } = element.getBoundingClientRect();
    return [(clientX - left) * 100 / width, (clientY - top) * 100 / height];
};
