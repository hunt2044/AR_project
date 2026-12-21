using UnityEngine;
using UnityEngine.UI;

namespace ARGlobe
{
    public class CityRef : MonoBehaviour
    {
        [SerializeField] MeshRenderer dotRenderer;
        [SerializeField] SphereCollider hitArea;
        public City city;
        internal float WorldRadius => Mathf.Abs(transform.lossyScale.x) * hitArea.radius;
        internal Vector3 direction;
        internal Text label;

        internal void Bind(City data, Vector3 localDirection, float distance, float diameter, Material material)
        {
            city = data;
            name = city.name;
            direction = localDirection;
            transform.localPosition = direction * distance;
            transform.localScale = Vector3.one * diameter;
            dotRenderer.sharedMaterial = material;
        }

        internal void Show()
        {
            dotRenderer.enabled = true;
            hitArea.enabled = true;
        }
    }
}
