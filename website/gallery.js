"use strict";

const gallery = document.querySelector(".gallery");

if (gallery) {
  const items = Array.from(gallery.querySelectorAll(".gallery-item"));
  const status = document.querySelector(".gallery-status");
  let currentIndex = 0;

  const showImage = (index) => {
    currentIndex = (index + items.length) % items.length;

    items.forEach((item, itemIndex) => {
      const offset = (itemIndex - currentIndex + items.length) % items.length;
      const isPrevious = offset === items.length - 1;
      const isActive = offset === 0;
      const isNext = offset === 1;

      item.classList.toggle("is-previous", isPrevious);
      item.classList.toggle("is-active", isActive);
      item.classList.toggle("is-next", isNext);
      item.setAttribute("aria-current", isActive ? "true" : "false");
      item.setAttribute(
        "aria-label",
        `${isActive ? "Current image" : "Show image"} ${itemIndex + 1} of ${items.length}`
      );
    });

    status.textContent = `${currentIndex + 1} / ${items.length}`;
  };

  gallery.querySelector("[data-gallery-previous]").addEventListener("click", () => {
    showImage(currentIndex - 1);
  });

  gallery.querySelector("[data-gallery-next]").addEventListener("click", () => {
    showImage(currentIndex + 1);
  });

  items.forEach((item, index) => {
    item.addEventListener("click", () => showImage(index));
  });

  showImage(currentIndex);
}